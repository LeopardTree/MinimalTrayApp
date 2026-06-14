using Microsoft.Win32;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Timers;
using System.Windows.Forms;
using System;
static class Program
{
    [STAThread]
    static void Main()
    {
        AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
        {
            // KÖR ÅTERSTÄLLNINGSKODEN HÄR vid krasch
            WindowsColorFilter.DisableGrayScale();

            // Visa felmeddelande
            Exception ex = e.ExceptionObject as Exception;
            MessageBox.Show($"Fatal Error: {ex.Message}", "Critical Failure", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new TrayAppContext());
    }
}
public class TrayAppContext : ApplicationContext
{
    private NotifyIcon trayIcon;
    private bool minimalMode = false;
    //private System.Timers.Timer minimalModeTimer; // Timer for 15-minute popup
    private DateTime? minimalModeDisabledUntil = null;
    private System.Windows.Forms.Timer disableTimer; // UI timer for re-enabling
    private System.Windows.Forms.Timer scheduleTimer;
    private DateTime? lastWarnedStart = null;
    private const int APPCOMMAND_VOLUME_DOWN = 0x90000; 
    private const int APPCOMMAND_VOLUME_UP = 0xA0000;   

    public TrayAppContext()
    {
        trayIcon = new NotifyIcon()
        {
            Icon = SystemIcons.Application,
            ContextMenu = new ContextMenu(new MenuItem[]
            {
                new MenuItem("Toggle Minimal Mode", ToggleMinimalMode),
                new MenuItem("Disable", DisableMinimalModePrompt)
            }),
            Visible = true,
            Text = "Minimal Tray App"
        };

        // Ensure auto-start
        //SetAutoStart(false); // don't use this code

        // Lägg till händelsehanterare för att hantera att applikationen stängs.
        Application.ApplicationExit += new EventHandler(OnApplicationExit);

        // Start schedule timer to check minimal mode window every minute
        scheduleTimer = new System.Windows.Forms.Timer();
        scheduleTimer.Interval = 60 * 1000; // 1 minute
        scheduleTimer.Tick += ScheduleTimer_Tick;
        scheduleTimer.Start();
        ScheduleTimer_Tick(null, null); // Initial check
    }

    // Denna metod körs när Application.Exit() anropas eller när den sista formen stängs
    private void OnApplicationExit(object sender, EventArgs e)
    {
        // KÖR ÅTERSTÄLLNINGSKODEN HÄR
        WindowsColorFilter.DisableGrayScale();

        // Städa upp ikonen
        trayIcon.Visible = false;
    }

    // Antag att du har en Quit/Exit meny-knapp som kallar denna metod
    private void Exit_Click(object sender, EventArgs e)
    {
        Application.Exit();
    }

    private void ScheduleTimer_Tick(object sender, EventArgs e)
    {
        if (minimalModeDisabledUntil.HasValue && DateTime.Now < minimalModeDisabledUntil.Value)
            return; // Don't auto-enable if disabled

        DateTime now = DateTime.Now;

        // Determine if we are currently within the minimal window
        bool currentlyInWindow = IsWithinMinimalWindow(now);

        // Compute next scheduled start time for minimal mode
        DateTime nextStart = GetNextMinimalStart(now);
        TimeSpan timeUntilStart = nextStart - now;

        if (currentlyInWindow && !minimalMode)
        {
            // We are inside the minimal window: activate immediately
            minimalMode = true;
            WindowsColorFilter.EnableGrayScale();
            MuteSystemVolume();
            RestrictApps();
            lastWarnedStart = null;
        }
        else if (!currentlyInWindow && minimalMode)
        {
            // We left the window: deactivate
            minimalMode = false;
            WindowsColorFilter.DisableGrayScale();
            UnmuteSystemVolume();
            lastWarnedStart = null;
        }
        else if (!minimalMode)
        {
            // We're not in minimal mode and not currently inside the window --
            // show a single warning 5 minutes before the nextStart.
            var fiveMinutes = TimeSpan.FromMinutes(5);

            if (timeUntilStart > TimeSpan.Zero && timeUntilStart <= fiveMinutes)
            {
                // Only warn once per scheduled start
                if (!lastWarnedStart.HasValue || lastWarnedStart.Value != nextStart)
                {
                    try
                    {
                        MessageBox.Show(
                            "Minimal mode will get activated in 5 minutes. Please save your current work",
                            "Minimal mode incoming",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning,
                            MessageBoxDefaultButton.Button1,
                            MessageBoxOptions.DefaultDesktopOnly
                        );
                    }
                    catch { } // swallow any exception from MessageBox
                    lastWarnedStart = nextStart;
                }
            }
            else
            {
                // Reset warning for future starts
                lastWarnedStart = null;
            }
        }
    }

    private bool IsWithinMinimalWindow(DateTime now)
    {
        DayOfWeek day = now.DayOfWeek;
        int hour = now.Hour;

        if (day == DayOfWeek.Saturday)
        {
            // Saturday: 21:00 - 6:00 (next day)
            return (hour >= 21 || hour < 6);
        }
        else
        {
            // Sunday-Friday: 20:00 - 6:00 (next day)
            return (hour >= 20 || hour < 6);
        }
    }

    private DateTime GetNextMinimalStart(DateTime now)
    {
        // Determine today's start hour
        int startHourToday = (now.DayOfWeek == DayOfWeek.Saturday) ? 21 : 20;
        DateTime startToday = new DateTime(now.Year, now.Month, now.Day, startHourToday, 0, 0);

        if (now < startToday)
            return startToday;

        // Otherwise, return tomorrow's start
        DateTime tomorrow = now.Date.AddDays(1);
        int startHourTomorrow = (tomorrow.DayOfWeek == DayOfWeek.Saturday) ? 21 : 20;
        DateTime startTomorrow = new DateTime(tomorrow.Year, tomorrow.Month, tomorrow.Day, startHourTomorrow, 0, 0);
        return startTomorrow;
    }

    private void ToggleMinimalMode(object sender, EventArgs e)
    {
        if (minimalModeDisabledUntil.HasValue && DateTime.Now < minimalModeDisabledUntil.Value)
        {
            MessageBox.Show($"Minimal mode is disabled until {minimalModeDisabledUntil.Value}.", "Disabled", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        minimalMode = !minimalMode;
        if (minimalMode)
        {
            WindowsColorFilter.EnableGrayScale();
            MuteSystemVolume();
            RestrictApps();
            //StartMinimalModeTimer();
        }
        else
        {
            WindowsColorFilter.DisableGrayScale();
            UnmuteSystemVolume();
            //StopMinimalModeTimer();
        }
    }

    private void MuteSystemVolume()
    {
        SendMessageW(new IntPtr(0xFFFF), WM_APPCOMMAND, IntPtr.Zero, (IntPtr)APPCOMMAND_VOLUME_MUTE);
    }

    private void UnmuteSystemVolume()
    {
        SendMessageW(new IntPtr(0xFFFF), WM_APPCOMMAND, IntPtr.Zero, (IntPtr)APPCOMMAND_VOLUME_MUTE);
    }

    private void RestrictApps()
    {
        var allowed = new[] { "msedge" };
        var toKill = new[]
        {
            "chrome", "firefox", "opera", "steam", "discord", /*"devenv"*/
        };

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                string pname = proc.ProcessName.ToLower();
                if (!allowed.Contains(pname) && toKill.Any(k => pname ==k))
                {
                    proc.Kill();
                }
            }
            catch { }
        }
    }

    //// --- Minimal Mode Timer and MessageBox ---
    //private void StartMinimalModeTimer()
    //{
    //    if (minimalModeTimer == null)
    //    {
    //        minimalModeTimer = new System.Timers.Timer(15 * 60 * 1000); // 15 minutes
    //        minimalModeTimer.Elapsed += MinimalModeTimer_Elapsed;
    //        minimalModeTimer.AutoReset = true;
    //    }
    //    minimalModeTimer.Start();
    //    ShowMinimalModeMessage();
    //}

    //private void StopMinimalModeTimer()
    //{
    //    if (minimalModeTimer != null)
    //    {
    //        minimalModeTimer.Stop();
    //    }
    //}

    //private void MinimalModeTimer_Elapsed(object sender, ElapsedEventArgs e)
    //{
    //    ShowMinimalModeMessage();
    //}

    //private void ShowMinimalModeMessage()
    //{
    //    DialogResult result = MessageBox.Show(
    //        "The computer is in minimal mode, and should not be used, do you want to turn off the computer?",
    //        "Minimal Mode",
    //        MessageBoxButtons.YesNo,
    //        MessageBoxIcon.Warning,
    //        MessageBoxDefaultButton.Button2,
    //        MessageBoxOptions.DefaultDesktopOnly
    //    );

    //    if (result == DialogResult.Yes)
    //    {
    //        ShutdownComputer();
    //    }
    //}

    private void ShutdownComputer()
    {
        try
        {
            Process.Start(new ProcessStartInfo("shutdown", "/s /t 0")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
        catch { }
    }
    // --- End Minimal Mode Timer and MessageBox ---

    private void SetAutoStart(bool enable)
    {
        string runKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        string appName = "MinimalTrayApp";
        string exePath = Application.ExecutablePath;

        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(runKey, true))
        {
            if (enable)
                key.SetValue(appName, exePath);
            else
                key.DeleteValue(appName, false);
        }
    }

    // --- Disable Minimal Mode Logic ---
    private void DisableMinimalModePrompt(object sender, EventArgs e)
    {
        // Step 1: Choose duration
        int hours = ShowDisableDurationDialog();
        if (hours == 0) return;

        // Step 2: 5 confirmations
        for (int i = 0; i < 5; i++)
        {
            var confirm = MessageBox.Show("Do you really want to disable?", "Confirm Disable", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, MessageBoxOptions.DefaultDesktopOnly);
            if (confirm != DialogResult.Yes)
                return;
        }

        // Step 3: Password prompt
        using (var pwdForm = new PasswordPromptForm())
        {
            if (pwdForm.ShowDialog() != DialogResult.OK || pwdForm.PasswordText != "Write the password")
            {
                MessageBox.Show("Incorrect password.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
        }

        // Step 4: Actually disable
        minimalModeDisabledUntil = DateTime.Now.AddHours(hours);
        if (minimalMode)
        {
            minimalMode = false;
            WindowsColorFilter.DisableGrayScale();
            UnmuteSystemVolume();
            //StopMinimalModeTimer();
        }
        if (disableTimer == null)
        {
            disableTimer = new System.Windows.Forms.Timer();
            disableTimer.Interval = 60 * 1000; // check every minute
            disableTimer.Tick += DisableTimer_Tick;
        }
        disableTimer.Start();
        MessageBox.Show($"Minimal mode disabled for {hours} hour(s).", "Disabled", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void DisableTimer_Tick(object sender, EventArgs e)
    {
        if (minimalModeDisabledUntil.HasValue && DateTime.Now >= minimalModeDisabledUntil.Value)
        {
            minimalModeDisabledUntil = null;
            disableTimer.Stop();
            MessageBox.Show("Minimal mode can now be enabled again.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private int ShowDisableDurationDialog()
    {
        var result = MessageBox.Show("Disable for 1 hour?\n(Yes = 1 hour, No = 2 hours, Cancel = 3 hours)", "Disable Duration", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1, MessageBoxOptions.DefaultDesktopOnly);
        if (result == DialogResult.Yes) return 1;
        if (result == DialogResult.No) return 2;
        if (result == DialogResult.Cancel) return 3;
        return 0;
    }
    // --- End Disable Minimal Mode Logic ---

    // No Exit button anymore

    // Windows API for volume control
    private const int WM_APPCOMMAND = 0x319;
    private const int APPCOMMAND_VOLUME_MUTE = 0x80000;

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);
}

public static class WindowsColorFilter
{
    private const string RegistryKeyPath = @"Software\Microsoft\ColorFiltering";
    private const string ActiveValueName = "Active";
    // FilterType-värdet behöver inte ändras vid inaktivering.
    // Vi sätter bara 'Active' till 0.

    // Värdet 0 motsvarar Grayscale-filtret i Windows
    private const int GrayscaleFilterType = 0;

    /// <summary>
    /// Aktiverar Windows färgfilter (Grayscale) och tvingar fram ändringen.
    /// </summary>
    public static void EnableGrayScale()
    {
        try
        {
            // 1. Ändra registret
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryKeyPath, true))
            {
                if (key != null)
                {
                    key.SetValue(ActiveValueName, 1, RegistryValueKind.DWord);
                    key.SetValue("FilterType", GrayscaleFilterType, RegistryValueKind.DWord);
                }
            }

            // 2. SIMULERA TANGENTRYCKNINGEN FÖR ATT TILLÄMPA ÄNDRINGEN
            NativeMethods.SimulateWinCtrlC();

            Console.WriteLine("Windows Grayscale färgfilter är aktiverat och uppdaterat.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Ett fel uppstod vid aktivering: {ex.Message}");
        }
    }

    /// <summary>
    /// Inaktiverar Windows färgfilter och tvingar fram ändringen.
    /// </summary>
    public static void DisableGrayScale()
    {
        try
        {
            // 1. Ändra registret
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryKeyPath, true))
            {
                if (key != null)
                {
                    key.SetValue(ActiveValueName, 0, RegistryValueKind.DWord);
                }
            }

            // 2. SIMULERA TANGENTRYCKNINGEN FÖR ATT TILLÄMPA ÄNDRINGEN
            NativeMethods.SimulateWinCtrlC();

            Console.WriteLine("Windows färgfilter är inaktiverat. Visning återställd till fullfärg.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Ett fel uppstod vid inaktivering: {ex.Message}");
        }
    }
}

public static class NativeMethods
{
    // Konstanten för kortkommandot (Win + Ctrl + C)
    private const int VK_LWIN = 0x5B;
    private const int VK_LCONTROL = 0x11;
    private const int VK_C = 0x43;

    // Används i INPUT.dwFlags
    private const uint KEYEVENTF_KEYUP = 0x0002;

    // INPUT-typ för tangentbordshändelser
    private const int INPUT_KEYBOARD = 1;

    // Struct för keyboard-input data
    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    // Struct som definierar den generella input-strukturen
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public int type;
        public INPUTUNION U;
    }

    // Union för INPUT, som kan vara keyboard, mouse, eller hardware
    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION
    {
        [FieldOffset(0)]
        public KEYBDINPUT ki;
    }

    // Windows API funktion för att skicka inmatningshändelser
    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    // Hjälpfunktion för att simulera en tangenttryckning
    public static void SendKey(ushort key, bool up)
    {
        INPUT input = new INPUT();
        input.type = INPUT_KEYBOARD;
        input.U.ki.wVk = key;
        input.U.ki.dwFlags = up ? KEYEVENTF_KEYUP : 0;

        // Storleken på INPUT-strukturen
        int size = Marshal.SizeOf(typeof(INPUT));

        // Skicka inmatningen
        SendInput(1, new INPUT[] { input }, size);
    }

    /// <summary>
    /// Simulerar kortkommandot Win + Ctrl + C för att aktivera/avaktivera färgfiltret.
    /// </summary>
    public static void SimulateWinCtrlC()
    {
        // 1. Tryck ner Win, Ctrl, och C
        SendKey(VK_LWIN, false);
        SendKey(VK_LCONTROL, false);
        SendKey(VK_C, false);

        // 2. Släpp Win, Ctrl, och C (I omvänd ordning rekommenderas)
        SendKey(VK_C, true);
        SendKey(VK_LCONTROL, true);
        SendKey(VK_LWIN, true);
    }
}

// Password prompt form
public class PasswordPromptForm : Form
{
    public string PasswordText => textBox.Text;
    private TextBox textBox;

    public PasswordPromptForm()
    {
        this.Text = "Write the password:";
        this.Width = 350;
        this.Height = 120;
        this.FormBorderStyle = FormBorderStyle.FixedDialog;
        this.StartPosition = FormStartPosition.CenterScreen;
        this.MaximizeBox = false;
        this.MinimizeBox = false;
        this.TopMost = true;

        var label = new Label() { Left = 10, Top = 10, Text = "Write the password:", Width = 320 };
        textBox = new TextBox() { Left = 10, Top = 35, Width = 320 };
        var okButton = new Button() { Text = "OK", Left = 250, Width = 80, Top = 65, DialogResult = DialogResult.OK };

        okButton.Click += (sender, e) => { this.DialogResult = DialogResult.OK; this.Close(); };

        this.Controls.Add(label);
        this.Controls.Add(textBox);
        this.Controls.Add(okButton);

        this.AcceptButton = okButton;
    }
}