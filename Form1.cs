using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Gma.System.MouseKeyHook;


namespace AutoPrinter
{
    public partial class Form1 : Form
    {

        private SerialPort serialPort;
        private IKeyboardMouseEvents globalHook;
        private List<string> macroActions = new List<string>();
        private long lastTimestamp;
        private Dictionary<string, Action> playbackKeyActions;

        public Form1()
        {
            InitializeComponent();

            playbackKeyActions = new Dictionary<string, Action>()
            {
                { "*", SpecificFunction }
                // Puedes añadir más teclas y funciones aquí
            };
        }

        #region Recording

        private void btnStartRecording_Click(object sender, EventArgs e)
        {
            macroActions.Clear();
            lastTimestamp = DateTime.Now.Ticks;

            globalHook = Hook.GlobalEvents();
            globalHook.MouseDownExt += GlobalHook_MouseDownExt;
            globalHook.KeyDown += GlobalHook_KeyDown;
            globalHook.MouseWheelExt += GlobalHook_MouseWheelExt; // 👈 FALTA ESTO

            Log("Grabación iniciada (global)");
        }

        private void btnStopRecording_Click(object sender, EventArgs e)
        {
            if (globalHook != null)
            {
                globalHook.MouseDownExt -= GlobalHook_MouseDownExt;
                globalHook.KeyDown -= GlobalHook_KeyDown;
                globalHook.MouseWheelExt -= GlobalHook_MouseWheelExt; // 👈 Y ESTO TAMBIÉN
                globalHook.Dispose();
            }

            string macrosDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "macros");
            Directory.CreateDirectory(macrosDir);

            string macroName = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string path = Path.Combine(macrosDir, macroName + ".macro");

            File.WriteAllLines(path, macroActions);

            Log($"Macro Saved As {path}");
            LoadMacros();
        }

        private void GlobalHook_MouseDownExt(object sender, MouseEventExtArgs e)
        {
            RecordMouse(e.Button, e.X, e.Y);
        }

        private void GlobalHook_KeyDown(object sender, KeyEventArgs e)
        {
            RecordAction($"KEY_DOWN {e.KeyCode}");
        }

        private void RecordMouse(MouseButtons button, int x, int y)
        {
            long now = DateTime.Now.Ticks;
            long delta = (now - lastTimestamp) / TimeSpan.TicksPerMillisecond;
            lastTimestamp = now;

            macroActions.Add($"MOUSE_CLICK {button} {x} {y} {delta}");
            Log($"Mouse {button} in ({x},{y}) Δ={delta}ms");
        }

        private void RecordAction(string action)
        {
            long now = DateTime.Now.Ticks;
            long delta = (now - lastTimestamp) / TimeSpan.TicksPerMillisecond;
            lastTimestamp = now;

            macroActions.Add($"{action} {delta}");
            Log($"Action: {action} Δ={delta}ms");
        }

        #endregion

        #region Playback


        private void GlobalHook_MouseWheelExt(object sender, MouseEventExtArgs e)
        {
            RecordScroll(e.Delta, e.X, e.Y);
        }

        private void RecordScroll(int delta, int x, int y)
        {
            long now = DateTime.Now.Ticks;
            long timeDiff = (now - lastTimestamp) / TimeSpan.TicksPerMillisecond;
            lastTimestamp = now;

            macroActions.Add($"MOUSE_SCROLL {delta} {x} {y} {timeDiff}");
            Log($"Scroll {delta} en ({x},{y}) Δ={timeDiff}ms");
        }



        private void btnPlayMacro_Click(object sender, EventArgs e)
        {
            if (cbMacros.SelectedItem == null) return;

            string macrosDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "macros");
            string selectedFile = Path.Combine(macrosDir, cbMacros.SelectedItem.ToString());

            if (!File.Exists(selectedFile))
            {
                MessageBox.Show("Selected macro file not found!");
                return;
            }

            string[] lines = File.ReadAllLines(selectedFile);

            new Thread(() =>
            {
                foreach (var line in lines)
                {
                    var parts = line.Split(' ');
                    if (parts.Length < 2) continue;

                    // Último valor es el delay
                    int delay;
                    if (!int.TryParse(parts[parts.Length - 1], out delay)) delay = 0;
                    Thread.Sleep(delay);

                    if (parts[0] == "MOUSE_CLICK")
                    {
                        string btnStr = parts[1];
                        int x = int.Parse(parts[2]);
                        int y = int.Parse(parts[3]);
                        MouseButtons btn = (MouseButtons)Enum.Parse(typeof(MouseButtons), btnStr);

                        this.Invoke(new Action(() =>
                        {
                            Cursor.Position = new System.Drawing.Point(x, y);
                            mouse_event(GetMouseEvent(btn), 0, 0, 0, 0);
                        }));
                    }
                    else if (parts[0] == "KEY_DOWN")
                    {
                        string key = parts[1];

                        // Mapear teclas especiales
                        switch (key)
                        {
                            case "Space":
                                key = " ";
                                break;
                            case "Return":
                                key = "{ENTER}";
                                break;
                            case "Multiply": // Teclado numérico *
                            case "Oem8":     // Tecla * normal
                                key = "*";
                                break;
                            case "Tab":
                                key = "{TAB}";
                                break;
                            case "Back":
                                key = "{BACKSPACE}";
                                break;
                            case "Escape":
                                key = "{ESC}";
                                break;
                        }

                        this.Invoke(new Action(() =>
                        {
                            // Ejecutar función si está en el diccionario
                            if (playbackKeyActions.ContainsKey(key))
                                playbackKeyActions[key].Invoke();
                            else
                                SendKeys.Send(key);
                        }));
                    }
                    else if (parts[0] == "MOUSE_SCROLL")
                    {
                        int delta = int.Parse(parts[1]);
                        int x = int.Parse(parts[2]);
                        int y = int.Parse(parts[3]);

                        this.Invoke(new Action(() =>
                        {
                            Cursor.Position = new System.Drawing.Point(x, y);
                            mouse_event(0x0800, 0, 0, (uint)delta, 0); // MOUSEEVENTF_WHEEL
                        }));
                    }
                }
            }).Start();
        }

        #endregion

        #region Spec. Functions

        private void SpecificFunction()
        {
            Log("Macro * Will Execute in this moment");
        }

        #endregion

        #region WinAPI para clicks

        [DllImport("user32.dll")]
        private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, int dwExtraInfo);

        private uint GetMouseEvent(MouseButtons btn)
        {
            switch (btn)
            {
                case MouseButtons.Left: return 0x0002 | 0x0004;   // DOWN | UP
                case MouseButtons.Right: return 0x0008 | 0x0010;  // DOWN | UP
                case MouseButtons.Middle: return 0x0020 | 0x0040; // DOWN | UP
                default: return 0;
            }
        }

        #endregion

        private void Log(string msg)
        {
            txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}\r\n");
        }


        private void LoadMacros()
        {
            cbMacros.Items.Clear();

            string macrosDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "macros");
            Directory.CreateDirectory(macrosDir); // Create folder if it doesn't exist

            string[] files = Directory.GetFiles(macrosDir, "*.macro");

            foreach (string file in files)
            {
                cbMacros.Items.Add(Path.GetFileName(file));
            }

            if (cbMacros.Items.Count > 0)
                cbMacros.SelectedIndex = 0;
        }


        private void LoadSerialPorts()
        {
            cbPorts.Items.Clear(); // Limpia el ComboBox antes de agregar los nuevos valores
            string[] ports = SerialPort.GetPortNames(); // Obtiene todos los puertos COM disponibles

            foreach (string port in ports)
            {
                cbPorts.Items.Add(port);
            }

            if (cbPorts.Items.Count > 0)
                cbPorts.SelectedIndex = 0;
        }


        private void btnListen_Click(object sender, EventArgs e)
        {
            if (cbPorts.SelectedItem == null)
            {
                Log("No COM port selected.");
                return;
            }

            string portName = cbPorts.SelectedItem.ToString();

            if (serialPort != null && serialPort.IsOpen)
            {
                serialPort.Close();
                Log("Serial port closed.");
                btnListen.Text = "Listen";
                return;
            }

            serialPort = new SerialPort(portName, 9600, Parity.None, 8, StopBits.One);
            serialPort.DataReceived += SerialPort_DataReceived;

            try
            {
                serialPort.Open();
                Log($"Listening on {portName}...");
                btnListen.Text = "Stop Listening";
            }
            catch (Exception ex)
            {
                Log($"Error opening {portName}: {ex.Message}");
            }
        }



        private void SerialPort_DataReceived(object sender, SerialDataReceivedEventArgs e)
        {
            try
            {
                string data = serialPort.ReadLine().Trim(); // Lee hasta salto de línea
                if (!string.IsNullOrEmpty(data))
                {
                    // Muestra en el log en el hilo de UI
                    this.Invoke(new Action(() =>
                    {
                        Log($"ID:{data}");
                        btnPlayMacro_Click(sender, e);
                    }));
                }
            }
            catch (Exception ex)
            {
                this.Invoke(new Action(() =>
                {
                    Log($"Error reading serial: {ex.Message}");
                }));
            }
        }



        private void Form1_Load(object sender, EventArgs e)
        {
            LoadMacros();
            LoadSerialPorts();
        }

       
    }
}
