using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RiftSwitch
{
    internal static class GameGuard
    {
        internal static bool Blocks(string name)
        {
            return name.Equals("League of Legends", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("LeagueClient", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("VALORANT", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("2XKO", StringComparison.OrdinalIgnoreCase);
        }
        /// <summary>Un juego en ejecución (no el lobby): nunca se interrumpe.</summary>
        internal static bool IsGame(string name)
        {
            return name.Equals("League of Legends", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("VALORANT", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("2XKO", StringComparison.OrdinalIgnoreCase);
        }
        static bool Any(Func<string, bool> match)
        {
            Process[] processes;
            try { processes = Process.GetProcesses(); }
            catch { throw new InvalidOperationException("No se pudo comprobar si hay un juego abierto. Intentá otra vez."); }
            try
            {
                foreach (var p in processes)
                {
                    try { if (match(p.ProcessName)) return true; }
                    catch (InvalidOperationException) { }
                }
                return false;
            }
            finally { foreach (var p in processes) p.Dispose(); }
        }
        internal static bool GameRunning() { return Any(IsGame); }
        internal static bool LeagueClientRunning() { return Any(n => n.StartsWith("LeagueClient", StringComparison.OrdinalIgnoreCase)); }
        internal static void Check()
        {
            Process[] processes;
            try { processes = Process.GetProcesses(); }
            catch { throw new InvalidOperationException("No se pudo comprobar si hay un juego abierto. Intentá otra vez."); }
            try
            {
                foreach (var p in processes)
                {
                    string name;
                    try { name = p.ProcessName; }
                    catch (InvalidOperationException) { continue; } // Process already exited.
                    catch { throw new InvalidOperationException("No se pudo comprobar el estado de los juegos."); }
                    if (Blocks(name)) throw new InvalidOperationException("Cambio bloqueado: League of Legends u otro juego de Riot está abierto. Terminá la partida y cerrá el juego y el cliente de LoL normalmente. Podés dejar Riot Client abierto.");
                }
            }
            finally { foreach (var p in processes) p.Dispose(); }
        }
    }

    internal static class RiotClient
    {
        internal static string Detect(string configured)
        {
            if (!String.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
            var paths = new List<string>();
            try
            {
                string installs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Riot Games\RiotClientInstalls.json");
                if (File.Exists(installs))
                {
                    string json = File.ReadAllText(installs);
                    foreach (string key in new[] { "rc_default", "rc_live", "rc_beta" })
                    {
                        var m = System.Text.RegularExpressions.Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                        if (m.Success) paths.Add(m.Groups[1].Value.Replace("\\\\", "\\").Replace('/', '\\'));
                    }
                }
            }
            catch { /* Se prueban las ubicaciones habituales. */ }
            paths.Add(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), @"Riot Games\Riot Client\RiotClientServices.exe"));
            paths.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Riot Games\Riot Client\RiotClientServices.exe"));
            foreach (string drive in new[] { "D:\\", "E:\\" }) paths.Add(Path.Combine(drive, @"Riot Games\Riot Client\RiotClientServices.exe"));
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                try
                {
                    using (var uninstall = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (uninstall == null) continue;
                        foreach (var key in uninstall.GetSubKeyNames())
                        {
                            if (key.IndexOf("Riot", StringComparison.OrdinalIgnoreCase) < 0 && key.IndexOf("League", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            using (var product = uninstall.OpenSubKey(key))
                            {
                                var folder = product == null ? null : product.GetValue("InstallLocation") as string;
                                if (!String.IsNullOrEmpty(folder)) paths.Add(Path.Combine(folder, "RiotClientServices.exe"));
                            }
                        }
                    }
                }
                catch { /* Manual selection remains available. */ }
            }
            foreach (string path in paths) if (File.Exists(path)) return path;
            return null;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct TrustFile { public uint Size; [MarshalAs(UnmanagedType.LPWStr)] public string Path; public IntPtr Handle, KnownSubject; }
        [StructLayout(LayoutKind.Sequential)]
        struct TrustData
        {
            public uint Size; public IntPtr Policy, Sip;
            public uint UIChoice, Revocation, UnionChoice; public IntPtr File;
            public uint StateAction; public IntPtr StateData, URL;
            public uint Flags, UIContext; public IntPtr SignatureSettings;
        }
        [DllImport("wintrust.dll", ExactSpelling = true)]
        static extern int WinVerifyTrust(IntPtr hwnd, [In] ref Guid action, ref TrustData data);
        internal static string Verify(string path)
        {
            if (String.IsNullOrEmpty(path) || !Path.IsPathRooted(path) || path.StartsWith(@"\\", StringComparison.Ordinal) ||
                !String.Equals(Path.GetFileName(path), "RiotClientServices.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new InvalidOperationException("Elegí el archivo local RiotClientServices.exe de la instalación oficial.");
            VerifySignature(path);
            return FileVersionInfo.GetVersionInfo(path).FileVersion;
        }
        static void VerifySignature(string path)
        {
            var file = new TrustFile { Size = (uint)Marshal.SizeOf(typeof(TrustFile)), Path = path };
            var ptr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(TrustFile)));
            var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
            var data = new TrustData { Size = (uint)Marshal.SizeOf(typeof(TrustData)), UIChoice = 2, UnionChoice = 1,
                File = ptr, StateAction = 1, Flags = 0x1000 }; // Offline cache only, no network or UI.
            Marshal.StructureToPtr(file, ptr, false);
            try
            {
                if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) != 0)
                    throw new InvalidOperationException("Windows no pudo validar sin conexión la firma del cliente. Abrí Riot Client manualmente desde su acceso directo oficial.");
                using (var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))
                {
                    string signer = cert.GetNameInfo(X509NameType.SimpleName, false);
                    if (signer != "Riot Games, Inc." && signer != "Riot Games, Inc" && signer != "Riot Games Inc.")
                        throw new InvalidOperationException("El ejecutable no tiene una firma reconocida de Riot Games.");
                }
            }
            finally
            {
                data.StateAction = 2; WinVerifyTrust(new IntPtr(-1), ref action, ref data);
                Marshal.DestroyStructure(ptr, typeof(TrustFile)); Marshal.FreeHGlobal(ptr);
            }
        }
        delegate bool EnumProc(IntPtr hwnd, IntPtr param);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr param);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint rights, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int command);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        /// <summary>Ventana visible y firmada del cliente oficial bajo la carpeta de instalación, o Zero.</summary>
        internal static IntPtr FindWindow(string path)
        {
            IntPtr target = IntPtr.Zero;
            string root = Path.GetDirectoryName(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;
            EnumWindows(delegate(IntPtr hwnd, IntPtr unused)
            {
                if (!IsWindowVisible(hwnd)) return true;
                uint pid; GetWindowThreadProcessId(hwnd, out pid);
                IntPtr process = OpenProcess(0x1000, false, pid); // QUERY_LIMITED_INFORMATION only, never VM_READ.
                if (process == IntPtr.Zero) return true;
                try
                {
                    int size = 32768; var buffer = new StringBuilder(size);
                    if (!QueryFullProcessImageName(process, 0, buffer, ref size)) return true;
                    string candidate = buffer.ToString(), name = Path.GetFileName(candidate);
                    if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
                        (name != "Riot Client.exe" && name != "RiotClientUx.exe")) return true;
                    try { VerifySignature(candidate); } catch { return true; }
                    target = hwnd; return false;
                }
                finally { CloseHandle(process); }
            }, IntPtr.Zero);
            return target;
        }
        internal static void Open(string path)
        {
            Verify(path);
            GameGuard.Check();
            IntPtr target = FindWindow(path);
            GameGuard.Check();
            if (target != IntPtr.Zero)
            {
                if (IsIconic(target)) ShowWindow(target, 9);
                SetForegroundWindow(target);
            }
            else using (var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path) })) { }
        }
    }

    internal sealed class SecretClipboard : IDisposable
    {
        [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetClipboardData(uint format, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr memory);
        readonly Timer timer = new Timer { Interval = 250 };
        uint sequence; IntPtr ownerWindow; readonly Stopwatch lifetime = new Stopwatch(); bool owns;
        internal bool Pending { get { return owns; } }
        internal int Seconds { get { return owns ? Math.Max(0, (int)Math.Ceiling(12 - lifetime.Elapsed.TotalSeconds)) : 0; } }
        internal event Action Changed;
        internal SecretClipboard() { timer.Tick += delegate { if (owns && (lifetime.Elapsed.TotalSeconds >= 12 || GetClipboardSequenceNumber() != sequence || GetClipboardOwner() != ownerWindow)) Clear(); Notify(); }; }
        void Notify() { if (Changed != null) Changed(); }
        static void SetBlock(uint format, char[] chars)
        {
            if (format == 0) throw new Win32Exception();
            int bytes = chars == null ? 4 : (chars.Length + 1) * 2;
            IntPtr memory = GlobalAlloc(0x42, (UIntPtr)bytes);
            if (memory == IntPtr.Zero) throw new OutOfMemoryException();
            bool transferred = false;
            try
            {
                IntPtr buffer = GlobalLock(memory);
                if (buffer == IntPtr.Zero) throw new Win32Exception();
                try { if (chars != null) Marshal.Copy(chars, 0, buffer, chars.Length); }
                finally { GlobalUnlock(memory); }
                if (SetClipboardData(format, memory) == IntPtr.Zero) throw new Win32Exception();
                transferred = true;
            }
            finally
            {
                if (!transferred)
                {
                    IntPtr buffer = GlobalLock(memory);
                    if (buffer != IntPtr.Zero) { Vault.Zero(buffer, bytes); GlobalUnlock(memory); }
                    GlobalFree(memory);
                }
            }
        }
        /// <summary>Otros programas (historial de Windows, sincronizadores) abren el portapapeles un instante después de cada copia.</summary>
        static bool Open(IntPtr owner)
        {
            for (int i = 0; i < 25; i++) { if (OpenClipboard(owner)) return true; System.Threading.Thread.Sleep(20); }
            return false;
        }
        internal void Copy(IntPtr owner, char[] chars)
        {
            if (!Clear()) throw new InvalidOperationException("El portapapeles está ocupado. Intentá otra vez.");
            if (!Open(owner)) throw new InvalidOperationException("El portapapeles está ocupado. Intentá otra vez.");
            try
            {
                if (!EmptyClipboard()) throw new Win32Exception();
                // All suppression formats are set before the secret, atomically under the clipboard lock.
                SetBlock(RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"), null);
                SetBlock(RegisterClipboardFormat("CanIncludeInClipboardHistory"), null);
                SetBlock(RegisterClipboardFormat("CanUploadToCloudClipboard"), null);
                SetBlock(13, chars);
                ownerWindow = owner; owns = true; lifetime.Restart();
            }
            catch { EmptyClipboard(); throw; }
            finally { CloseClipboard(); }
            // Windows adds synthesized text formats at CloseClipboard, advancing the sequence.
            // Owner is also checked under the lock when clearing, so a competing copy is preserved.
            sequence = GetClipboardSequenceNumber();
            timer.Start(); Notify();
        }
        internal bool Clear()
        {
            if (!owns) return true;
            if (!Open(IntPtr.Zero)) return false;
            try
            {
                // Check while holding the lock: never erase a subsequent copy by the user.
                if (GetClipboardOwner() == ownerWindow && GetClipboardSequenceNumber() == sequence && !EmptyClipboard()) return false;
                owns = false; lifetime.Stop(); timer.Stop(); return true;
            }
            finally { CloseClipboard(); Notify(); }
        }
        public void Dispose() { Clear(); timer.Dispose(); }
    }
}
