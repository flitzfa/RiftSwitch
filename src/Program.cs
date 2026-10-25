using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using System.Reflection;

[assembly: AssemblyTitle("Rift Switch")]
[assembly: AssemblyDescription("Cambio de cuentas de Riot con un clic")]
[assembly: AssemblyCompany("Rift Switch")]
[assembly: AssemblyProduct("Rift Switch")]
[assembly: AssemblyVersion("2.1.0.0")]
[assembly: AssemblyFileVersion("2.1.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8.1")]

namespace RiftSwitch
{
    internal static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, ref MainForm.CopyData data);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        /// <summary>"--cuenta X" o "/cuenta X" (alias o identificador).</summary>
        static string AccountArgument(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].TrimStart('-', '/');
                if (String.Equals(a, "cuenta", StringComparison.OrdinalIgnoreCase) || String.Equals(a, "account", StringComparison.OrdinalIgnoreCase))
                    return i + 1 < args.Length ? args[i + 1].Trim() : null;
            }
            return null;
        }

        /// <summary>Pasa el pedido a la instancia abierta (por ejemplo, desde un acceso directo).</summary>
        static bool Forward(string key)
        {
            IntPtr hwnd = FindWindow(null, "Rift Switch");
            if (hwnd == IntPtr.Zero) return false;
            uint pid; GetWindowThreadProcessId(hwnd, out pid);
            try
            {
                using (var other = Process.GetProcessById((int)pid))
                using (var self = Process.GetCurrentProcess())
                    if (!String.Equals(other.ProcessName, self.ProcessName, StringComparison.OrdinalIgnoreCase)) return false;
            }
            catch { return false; }
            AllowSetForegroundWindow((int)pid);
            IntPtr text = Marshal.StringToHGlobalUni(key ?? "");
            try
            {
                var data = new MainForm.CopyData { dwData = (IntPtr)MainForm.CopyDataTag, cbData = (key ?? "").Length * 2, lpData = text };
                return SendMessage(hwnd, 0x004A, IntPtr.Zero, ref data) != IntPtr.Zero;
            }
            finally { Marshal.FreeHGlobal(text); }
        }

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            string account = AccountArgument(args);
            bool first;
            string user = WindowsIdentity.GetCurrent().User.Value;
            using (var mutex = new Mutex(true, @"Local\RiftSwitch-" + user, out first))
            {
                if (!first)
                {
                    if (!Forward(account)) MessageBox.Show("Rift Switch ya está abierto. Buscá su ícono en la bandeja de Windows.", "Rift Switch");
                    return;
                }
                try
                {
                    string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiftSwitch");
                    Store store;
                    try { store = new Store(folder); }
                    catch
                    {
                        MessageBox.Show("No se pudo abrir el archivo de cuentas. No se modificó.\n\nRevisá los permisos o recuperá accounts.xml.bak en:\n" + folder + "\n\nLas contraseñas siguen en el Administrador de credenciales de Windows.", "Rift Switch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) { Log.Write("Excepción: " + e.Exception); Look.Error(null, new Exception("La operación no se completó. Cerrá el diálogo y volvé a intentarlo.")); };
                    using (var main = new MainForm(store, account)) Application.Run(main);
                }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
