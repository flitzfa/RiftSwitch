using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace RiftSwitch
{
    /// <summary>Registro de diagnóstico local. Nunca recibe contraseñas ni tokens.</summary>
    internal static class Log
    {
        static readonly object gate = new object();
        internal static string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"RiftSwitch\debug.log");
        internal static void Write(string message)
        {
            lock (gate)
            {
                try
                {
                    var info = new FileInfo(FilePath);
                    if (info.Exists && info.Length > 256 * 1024) File.Copy(FilePath, FilePath + ".old", true);
                    if (info.Exists && info.Length > 256 * 1024) File.Delete(FilePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine, Encoding.UTF8);
                }
                catch { /* El registro es opcional. */ }
            }
        }
    }

    /// <summary>Procesos de Riot que mantienen abiertos los archivos de sesión.</summary>
    internal static class RiotProcesses
    {
        static readonly string[] Names = {
            "RiotClientServices", "Riot Client", "RiotClientUx", "RiotClientUxRender", "RiotClientCrashHandler",
            "LeagueClient", "LeagueClientUx", "LeagueClientUxRender", "LeagueCrashHandler", "LeagueCrashHandler64"
        };
        static bool Matches(string name)
        {
            foreach (string n in Names) if (String.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        static List<Process> Find()
        {
            var found = new List<Process>();
            foreach (var p in Process.GetProcesses())
            {
                bool keep = false;
                try { keep = Matches(p.ProcessName); } catch (InvalidOperationException) { }
                if (keep) found.Add(p); else p.Dispose();
            }
            return found;
        }
        internal static bool AnyRunning()
        {
            var list = Find(); bool any = list.Count > 0;
            foreach (var p in list) p.Dispose();
            return any;
        }
        /// <summary>Cierra Riot Client y el cliente de LoL: primero amablemente, después a la fuerza.</summary>
        internal static void CloseAll()
        {
            var list = Find();
            if (list.Count == 0) return;
            Log.Write("Cerrando " + list.Count + " procesos de Riot.");
            foreach (var p in list) { try { p.CloseMainWindow(); } catch { } }
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 2500 && AnyAlive(list)) Thread.Sleep(150);
            foreach (var p in list) { try { if (!p.HasExited) p.Kill(); } catch { } }
            while (watch.ElapsedMilliseconds < 12000 && AnyRunning()) Thread.Sleep(200);
            foreach (var p in list) p.Dispose();
            if (AnyRunning())
            {
                // Puede quedar uno nuevo lanzado por el propio cliente; un segundo intento.
                foreach (var p in Find()) { try { p.Kill(); } catch { } p.Dispose(); }
                Thread.Sleep(1000);
                if (AnyRunning()) throw new InvalidOperationException("Riot Client no se cerró. Cerrálo desde la bandeja de Windows y probá otra vez.");
            }
            Thread.Sleep(600); // Windows libera los archivos un instante después.
        }
        static bool AnyAlive(List<Process> list)
        {
            foreach (var p in list) { try { if (!p.HasExited) return true; } catch { } }
            return false;
        }
    }

    /// <summary>
    /// Copias por cuenta de los archivos de sesión de Riot Client ("Mantener sesión iniciada"),
    /// cifradas con DPAPI para el usuario actual de Windows. No contienen contraseñas.
    /// </summary>
    internal static class SessionVault
    {
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RiftSwitch.session.v1");
        internal static string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"RiftSwitch\sessions");
        internal static string RiotData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Riot Games\Riot Client\Data");
        static string LivePrivate { get { return Path.Combine(RiotData, "RiotGamesPrivateSettings.yaml"); } }
        static string LiveSessions { get { return Path.Combine(RiotData, "Sessions"); } }
        static string Folder(string id)
        {
            Guid g;
            if (!Guid.TryParseExact(id, "N", out g)) throw new ArgumentException("Identificador inválido.");
            return Path.Combine(Root, g.ToString("N"));
        }
        internal static bool Has(string id) { return File.Exists(Path.Combine(Folder(id), "private.bin")); }
        internal static HashSet<string> All()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try { if (Directory.Exists(Root)) foreach (var d in Directory.GetDirectories(Root)) if (File.Exists(Path.Combine(d, "private.bin"))) set.Add(Path.GetFileName(d)); }
            catch { }
            return set;
        }
        static byte[] ReadShared(string path)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var data = new byte[f.Length]; int read = 0;
                while (read < data.Length) { int n = f.Read(data, read, data.Length - read); if (n <= 0) break; read += n; }
                return data;
            }
        }
        /// <summary>¿El archivo vivo contiene un token de sesión persistente?</summary>
        internal static bool LiveHasToken()
        {
            try
            {
                if (!File.Exists(LivePrivate)) return false;
                byte[] data = ReadShared(LivePrivate);
                try
                {
                    string text = Encoding.UTF8.GetString(data);
                    return text.IndexOf("ssid", StringComparison.OrdinalIgnoreCase) >= 0 || data.Length >= 1024;
                }
                finally { Array.Clear(data, 0, data.Length); }
            }
            catch { return false; }
        }
        static void WriteEncrypted(string path, byte[] plain)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            byte[] cipher = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(path, cipher);
        }
        static byte[] ReadEncrypted(string path) { return ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser); }

        /// <summary>Guarda la sesión viva de Riot como la de esta cuenta. Reemplaza la anterior de forma atómica.</summary>
        internal static bool Save(string id)
        {
            if (!LiveHasToken()) { Log.Write("Sesión sin token: no se guarda (¿«Mantener sesión iniciada» desmarcado?)."); return false; }
            string final = Folder(id), temp = final + ".new", old = final + ".old";
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            byte[] data = ReadShared(LivePrivate);
            try { WriteEncrypted(Path.Combine(temp, "private.bin"), data); }
            finally { Array.Clear(data, 0, data.Length); }
            if (Directory.Exists(LiveSessions))
            {
                string baseDir = Path.GetFullPath(LiveSessions).TrimEnd('\\') + "\\";
                foreach (string file in Directory.GetFiles(LiveSessions, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.GetFullPath(file).Substring(baseDir.Length);
                    byte[] content;
                    try { content = ReadShared(file); } catch (IOException) { continue; }
                    try { WriteEncrypted(Path.Combine(Path.Combine(temp, "Sessions"), rel + ".bin"), content); }
                    finally { Array.Clear(content, 0, content.Length); }
                }
            }
            if (Directory.Exists(old)) Directory.Delete(old, true);
            if (Directory.Exists(final)) Directory.Move(final, old);
            Directory.Move(temp, final);
            if (Directory.Exists(old)) { try { Directory.Delete(old, true); } catch { } }
            Log.Write("Sesión guardada para la cuenta " + id.Substring(0, 6) + "….");
            return true;
        }
        /// <summary>Borra la sesión viva para que Riot muestre el formulario de ingreso. Requiere Riot cerrado.</summary>
        internal static void ClearLive()
        {
            Retry(delegate { if (File.Exists(LivePrivate)) File.Delete(LivePrivate); });
            Retry(delegate { if (Directory.Exists(LiveSessions)) Directory.Delete(LiveSessions, true); });
        }
        /// <summary>Windows puede retener un archivo un instante después de cerrar Riot.</summary>
        static void Retry(Action action)
        {
            for (int i = 0; ; i++)
            {
                try { action(); return; }
                catch (IOException) { if (i >= 6) throw; Thread.Sleep(400); }
                catch (UnauthorizedAccessException) { if (i >= 6) throw; Thread.Sleep(400); }
            }
        }
        /// <summary>Pone la sesión guardada de la cuenta en los archivos de Riot. Requiere Riot cerrado.</summary>
        internal static void Restore(string id)
        {
            string folder = Folder(id);
            byte[] data = ReadEncrypted(Path.Combine(folder, "private.bin"));
            ClearLive();
            Directory.CreateDirectory(RiotData);
            try { Retry(delegate { File.WriteAllBytes(LivePrivate, data); }); }
            finally { Array.Clear(data, 0, data.Length); }
            string saved = Path.Combine(folder, "Sessions");
            if (!Directory.Exists(saved)) return;
            string baseDir = Path.GetFullPath(saved).TrimEnd('\\') + "\\";
            foreach (string file in Directory.GetFiles(saved, "*.bin", SearchOption.AllDirectories))
            {
                string rel = Path.GetFullPath(file).Substring(baseDir.Length);
                rel = rel.Substring(0, rel.Length - 4);
                string target = Path.GetFullPath(Path.Combine(LiveSessions, rel));
                if (!target.StartsWith(Path.GetFullPath(LiveSessions).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                byte[] content = ReadEncrypted(file);
                try { Directory.CreateDirectory(Path.GetDirectoryName(target)); File.WriteAllBytes(target, content); }
                finally { Array.Clear(content, 0, content.Length); }
            }
        }
        internal static void Delete(string id)
        {
            string folder = Folder(id);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    /// <summary>API local de Riot Client (127.0.0.1, credenciales del lockfile). Solo existe mientras el cliente corre.</summary>
    internal sealed class LocalApi
    {
        readonly int port; readonly string auth;
        LocalApi(int port, string password)
        {
            this.port = port;
            auth = "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes("riot:" + password));
        }
        static LocalApi() { try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { } }
        internal static LocalApi TryOpen()
        {
            return FromLockfile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Riot Games\Riot Client\Config\lockfile"));
        }
        /// <summary>Lockfile "nombre:pid:puerto:clave:protocolo" (Riot Client o cliente de LoL).</summary>
        internal static LocalApi FromLockfile(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                string raw;
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(f)) raw = r.ReadToEnd().Trim();
                string[] parts = raw.Split(':');
                int port;
                if (parts.Length < 5 || !Int32.TryParse(parts[2], out port)) return null;
                return new LocalApi(port, parts[3]);
            }
            catch { return null; }
        }
        internal int Call(string method, string path, byte[] body, out string response)
        {
            response = "";
            var request = (HttpWebRequest)WebRequest.Create("https://127.0.0.1:" + port + path);
            request.Method = method; request.Proxy = null; request.Timeout = 6000; request.ReadWriteTimeout = 6000;
            request.Headers[HttpRequestHeader.Authorization] = auth;
            request.Accept = "application/json";
            // El cliente usa un certificado autofirmado; la URL está fijada al loopback.
            request.ServerCertificateValidationCallback = delegate { return true; };
            try
            {
                if (body != null)
                {
                    request.ContentType = "application/json";
                    request.ContentLength = body.Length;
                    using (var s = request.GetRequestStream()) s.Write(body, 0, body.Length);
                }
                else if (method != "GET") request.ContentLength = 0;
                using (var r = (HttpWebResponse)request.GetResponse())
                using (var reader = new StreamReader(r.GetResponseStream())) { response = reader.ReadToEnd(); return (int)r.StatusCode; }
            }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                if (r == null) return 0;
                using (r) using (var reader = new StreamReader(r.GetResponseStream())) { response = reader.ReadToEnd(); return (int)r.StatusCode; }
            }
            catch { return 0; }
        }
        /// <summary>Descarga binaria (íconos) desde la API local; null si falla.</summary>
        internal byte[] Download(string path)
        {
            try
            {
                var request = (HttpWebRequest)WebRequest.Create("https://127.0.0.1:" + port + path);
                request.Proxy = null; request.Timeout = 6000; request.ReadWriteTimeout = 6000;
                request.Headers[HttpRequestHeader.Authorization] = auth;
                request.ServerCertificateValidationCallback = delegate { return true; };
                using (var r = (HttpWebResponse)request.GetResponse())
                using (var stream = r.GetResponseStream())
                using (var ms = new MemoryStream())
                {
                    if ((int)r.StatusCode != 200) return null;
                    stream.CopyTo(ms); return ms.ToArray();
                }
            }
            catch { return null; }
        }
        internal bool Responds() { string r; return Call("GET", "/riotclient/region-locale", null, out r) != 0 || Call("GET", "/rso-auth/v1/authorization", null, out r) != 0; }

        static string lastProbe;
        static string Field(string json, string name)
        {
            var m = Regex.Match(json, "\"" + name + "\"\\s*:\\s*\"([^\"]{1,200})\"");
            return m.Success ? m.Groups[1].Value : null;
        }
        /// <summary>Solo los nombres de las claves del JSON (nunca los valores), para diagnosticar sin exponer tokens.</summary>
        static string Keys(string json)
        {
            var names = new List<string>();
            foreach (Match m in Regex.Matches(json, "\"([A-Za-z_][A-Za-z0-9_\\-]{0,40})\"\\s*:"))
                if (!names.Contains(m.Groups[1].Value) && names.Count < 15) names.Add(m.Groups[1].Value);
            return String.Join(",", names.ToArray());
        }
        static bool LooksLikePuuid(string v) { return !String.IsNullOrEmpty(v) && v.Length >= 30 && v.Length <= 100 && v.IndexOf(' ') < 0; }

        /// <summary>
        /// PUUID de la cuenta con sesión iniciada; "" si hay sesión pero no se pudo leer el PUUID; null si no hay sesión.
        /// Prueba varias rutas porque Riot las cambia entre versiones del cliente.
        /// </summary>
        internal string AuthorizedPuuid()
        {
            var probe = new StringBuilder();
            string r; int st;
            bool signedIn = false;

            // 1) Token de entitlements: "subject" es el PUUID. Es la ruta más estable (la usan las herramientas de VALORANT).
            st = Call("GET", "/entitlements/v1/token", null, out r);
            probe.Append("entitlements=").Append(st);
            if (st == 200)
            {
                string sub = Field(r, "subject");
                if (LooksLikePuuid(sub)) { Probe(probe, "ok"); return sub; }
                if (r.IndexOf("accessToken", StringComparison.Ordinal) >= 0) signedIn = true;
                probe.Append("[").Append(Keys(r)).Append("]");
            }
            // 2) Sesión de chat: trae "puuid" cuando hay alguien adentro.
            st = Call("GET", "/chat/v1/session", null, out r);
            probe.Append(" chat=").Append(st);
            if (st == 200)
            {
                string puuid = Field(r, "puuid");
                string state = Field(r, "state") ?? "";
                if (LooksLikePuuid(puuid) && state.IndexOf("disconnect", StringComparison.OrdinalIgnoreCase) < 0) { Probe(probe, "ok"); return puuid; }
                probe.Append("[").Append(Keys(r)).Append(" state=").Append(state).Append("]");
            }
            // 3) Rutas RSO, viejas y nuevas: el access token es un JWT cuyo "sub" es el PUUID.
            foreach (string path in new[] { "/rso-auth/v1/authorization/access-token", "/rso-auth/v1/authorization", "/riot-client-auth/v1/authorization" })
            {
                st = Call("GET", path, null, out r);
                probe.Append(" ").Append(path.Substring(path.LastIndexOf('/') + 1)).Append("=").Append(st);
                if (st != 200) continue;
                string puuid = PuuidFromAuthorization(r);
                if (LooksLikePuuid(puuid)) { Probe(probe, "ok"); return puuid; }
                if (r.IndexOf("token", StringComparison.OrdinalIgnoreCase) >= 0 && r.IndexOf("expir", StringComparison.OrdinalIgnoreCase) >= 0) signedIn = true;
                probe.Append("[").Append(Keys(r)).Append("]");
            }
            // 4) Información de la cuenta.
            st = Call("GET", "/rso-auth/v1/authorization/userinfo", null, out r);
            probe.Append(" userinfo=").Append(st);
            if (st == 200)
            {
                string sub = Field(r, "sub") ?? Field(r.Replace("\\\"", "\""), "sub");
                if (LooksLikePuuid(sub)) { Probe(probe, "ok"); return sub; }
                if (r.Length > 20) signedIn = true;
            }
            Probe(probe, signedIn ? "con sesión, sin PUUID" : "sin sesión");
            return signedIn ? "" : null;
        }
        static void Probe(StringBuilder probe, string verdict)
        {
            string line = probe.ToString() + " → " + verdict;
            if (line == lastProbe) return; // Solo se registra cuando cambia, para no llenar el registro.
            lastProbe = line;
            Log.Write("Sondeo de sesión: " + line);
        }
        internal static string PuuidFromAuthorization(string json)
        {
            var m = Regex.Match(json, "\"(?:token|accessToken)\"\\s*:\\s*\"(eyJ[A-Za-z0-9_\\-]+)\\.([A-Za-z0-9_\\-]+)\\.");
            if (!m.Success) return null;
            try
            {
                string payload = m.Groups[2].Value.Replace('-', '+').Replace('_', '/');
                payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
                var sub = Regex.Match(Encoding.UTF8.GetString(Convert.FromBase64String(payload)), "\"sub\"\\s*:\\s*\"([^\"]{1,100})\"");
                return sub.Success ? sub.Groups[1].Value : null;
            }
            catch { return null; }
        }
        internal bool CaptchaRequired()
        {
            string r;
            Call("GET", "/rso-authenticator/v1/authentication", null, out r);
            return r.IndexOf("hcaptcha", StringComparison.OrdinalIgnoreCase) >= 0 && r.IndexOf("\"data\"", StringComparison.Ordinal) >= 0;
        }
        internal enum LoginResult { Rejected, Submitted, Multifactor }
        /// <summary>Envía usuario y contraseña como lo haría el formulario.</summary>
        internal LoginResult CredentialLogin(string username, char[] password)
        {
            string r;
            Call("POST", "/rso-auth/v2/authorizations", Encoding.UTF8.GetBytes("{\"clientId\":\"riot-client\",\"trustLevels\":[\"always_trusted\"]}"), out r);
            byte[] body = CredentialsBody(username, password);
            int status;
            try { status = Call("PUT", "/rso-auth/v1/session/credentials", body, out r); }
            finally { Array.Clear(body, 0, body.Length); }
            string lower = r.ToLowerInvariant();
            bool ok = status >= 200 && status < 300 && lower.IndexOf("captcha", StringComparison.Ordinal) < 0 && lower.IndexOf("failure", StringComparison.Ordinal) < 0 && lower.IndexOf("invalid", StringComparison.Ordinal) < 0;
            bool mfa = ok && lower.IndexOf("multifactor", StringComparison.Ordinal) >= 0;
            Log.Write("Login por API local: HTTP " + status + (mfa ? " (pide código de verificación)" : ok ? " (enviado)" : lower.Contains("captcha") ? " (pide captcha)" : " (rechazado)"));
            return mfa ? LoginResult.Multifactor : ok ? LoginResult.Submitted : LoginResult.Rejected;
        }
        /// <summary>JSON del ingreso armado sin pasar la contraseña por un string inmutable.</summary>
        internal static byte[] CredentialsBody(string username, char[] password)
        {
            char[] buffer = new char[(username.Length + password.Length) * 6 + 64];
            int n = 0;
            try
            {
                Action<string> raw = delegate(string text) { foreach (char c in text) buffer[n++] = c; };
                Action<char> esc = delegate(char c)
                {
                    if (c == '"' || c == '\\') { buffer[n++] = '\\'; buffer[n++] = c; }
                    else if (c < 0x20) { string hex = ((int)c).ToString("x4"); buffer[n++] = '\\'; buffer[n++] = 'u'; foreach (char h in hex) buffer[n++] = h; }
                    else buffer[n++] = c;
                };
                raw("{\"username\":\""); foreach (char c in username) esc(c);
                raw("\",\"password\":\""); foreach (char c in password) esc(c);
                raw("\",\"persistLogin\":true}");
                return Encoding.UTF8.GetBytes(buffer, 0, n);
            }
            finally { Array.Clear(buffer, 0, buffer.Length); }
        }
        internal bool LaunchProduct(string product)
        {
            string r;
            int status = Call("POST", "/product-launcher/v1/products/" + product + "/patchlines/live", null, out r);
            Log.Write("Abrir " + product + " por API local: HTTP " + status);
            return status >= 200 && status < 300 && r.IndexOf("errorCode", StringComparison.Ordinal) < 0;
        }
    }

    /// <summary>Escribe en el formulario oficial con teclado simulado, solo mientras la ventana de Riot esté al frente.</summary>
    internal static class AutoTyper
    {
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion u; }
        [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int command);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        const uint KEYUP = 0x2, UNICODE = 0x4;
        const ushort VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_SPACE = 0x20, VK_A = 0x41;
        const int TabsToStaySignedIn = 6; // Desde PASSWORD hasta «Stay signed in», medido a mano en el formulario de Riot.

        static INPUT Key(ushort vk, ushort scan, uint flags)
        { return new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags } } }; }
        static void Send(INPUT[] inputs)
        {
            try { if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT))) != inputs.Length) throw new InvalidOperationException("Windows bloqueó el teclado simulado (¿Riot se abrió como administrador?)."); }
            finally { Array.Clear(inputs, 0, inputs.Length); }
        }
        static void Tap(ushort vk) { Send(new[] { Key(vk, 0, 0), Key(vk, 0, KEYUP) }); }

        internal static bool Focus(IntPtr hwnd)
        {
            for (int i = 0; i < 12; i++)
            {
                if (!IsWindow(hwnd)) return false;
                if (IsIconic(hwnd)) ShowWindow(hwnd, 9);
                // Un toque de Alt permite que Windows acepte el cambio de foco desde otra aplicación.
                Send(new[] { Key(VK_MENU, 0, 0), Key(VK_MENU, 0, KEYUP) });
                BringWindowToTop(hwnd); SetForegroundWindow(hwnd);
                Thread.Sleep(150);
                if (GetForegroundWindow() == hwnd) return true;
            }
            return false;
        }
        static void Guard(IntPtr hwnd)
        {
            if (GetForegroundWindow() != hwnd) throw new OperationCanceledException("Se cambió de ventana durante el ingreso: se detuvo la escritura para no enviar datos a otra aplicación.");
        }
        static void TypeText(IntPtr hwnd, char[] text)
        {
            foreach (char c in text)
            {
                Guard(hwnd);
                Send(new[] { Key(0, c, UNICODE), Key(0, c, UNICODE | KEYUP) });
                Thread.Sleep(12);
            }
        }
        /// <summary>Usuario, Tab, contraseña, Enter en el formulario de Riot (el campo de usuario tiene el foco al cargar).</summary>
        internal static void Login(IntPtr hwnd, string username, char[] password)
        {
            if (!Focus(hwnd)) throw new InvalidOperationException("No se pudo traer Riot Client al frente para escribir.");
            Thread.Sleep(250); Guard(hwnd);
            Send(new[] { Key(VK_CONTROL, 0, 0), Key(VK_A, 0, 0), Key(VK_A, 0, KEYUP), Key(VK_CONTROL, 0, KEYUP) });
            char[] user = username.ToCharArray();
            TypeText(hwnd, user);
            Guard(hwnd); Tap(VK_TAB); Thread.Sleep(120);
            TypeText(hwnd, password);
            // Marca «Stay signed in» (viene desmarcada) y vuelve a PASSWORD: Enter ahí envía sin tocar los botones de Google/Facebook.
            for (int i = 0; i < TabsToStaySignedIn; i++) { Guard(hwnd); Tap(VK_TAB); Thread.Sleep(60); }
            Guard(hwnd); Tap(VK_SPACE); Thread.Sleep(80);
            for (int i = 0; i < TabsToStaySignedIn; i++) { Guard(hwnd); Send(new[] { Key(VK_SHIFT, 0, 0), Key(VK_TAB, 0, 0), Key(VK_TAB, 0, KEYUP), Key(VK_SHIFT, 0, KEYUP) }); Thread.Sleep(60); }
            Guard(hwnd); Tap(VK_RETURN);
            Log.Write("Formulario completado con teclado simulado.");
        }
    }

    internal enum SwitchOutcome { LoggedIn, NeedsManual }
    internal sealed class SwitchCanceledException : Exception { internal SwitchCanceledException() : base("Cambio cancelado.") { } }

    /// <summary>Lo que el motor necesita de la interfaz. Se invoca en el hilo de la interfaz.</summary>
    internal interface ISwitchHost
    {
        void Progress(string text);
        void SetActive(string accountId);
        void SetPuuid(string accountId, string puuid);
    }

    /// <summary>Cambio de cuenta completo: cerrar, guardar la sesión saliente, restaurar la entrante, abrir e ingresar.</summary>
    internal sealed class SwitchEngine
    {
        readonly ISwitchHost host;
        readonly string riotPath;
        readonly bool autoType;
        readonly List<Account> accounts;
        readonly string activeId;
        internal SwitchEngine(ISwitchHost host, string riotPath, bool autoType, List<Account> accounts, string activeId)
        { this.host = host; this.riotPath = riotPath; this.autoType = autoType; this.accounts = accounts; this.activeId = activeId; }

        volatile bool canceled;
        /// <summary>Corta el cambio en el próximo paso de espera.</summary>
        internal void Cancel() { canceled = true; Log.Write("Cambio cancelado por el usuario."); }
        bool Wait(Func<bool> condition, int milliseconds, int step)
        {
            var w = Stopwatch.StartNew();
            while (w.ElapsedMilliseconds < milliseconds)
            {
                if (canceled) throw new SwitchCanceledException();
                if (condition()) return true;
                Thread.Sleep(step);
            }
            return condition();
        }
        /// <summary>¿Hay sesión? Si el juego elegido ya arrancó, seguro que sí (Riot solo lo abre con alguien adentro).</summary>
        string SignedIn(LocalApi api, Account target)
        {
            string puuid = api.AuthorizedPuuid();
            if (puuid == null && !String.IsNullOrEmpty(target.Game) && GameStarted(target.Game)()) { Log.Write("El juego arrancó: se da la sesión por iniciada."); return ""; }
            return puuid;
        }
        Account ById(string id) { foreach (var a in accounts) if (a.Id == id) return a; return null; }
        Account ByPuuid(string puuid)
        {
            if (String.IsNullOrEmpty(puuid)) return null;
            foreach (var a in accounts) if (String.Equals(a.Puuid, puuid, StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }

        /// <summary>Cierra Riot guardando antes la sesión de la cuenta que estaba adentro.</summary>
        internal void CloseAndSave(bool clearAfter)
        {
            if (GameGuard.GameRunning()) throw new InvalidOperationException("Hay una partida abierta (LoL, VALORANT o 2XKO). Terminála y cerrá el juego antes de cambiar de cuenta.");
            Account owner = null; string puuid = null;
            if (RiotProcesses.AnyRunning())
            {
                var api = LocalApi.TryOpen();
                if (api != null) puuid = api.AuthorizedPuuid();
                if (puuid == null) Log.Write("Riot abierto sin sesión iniciada (o API local no disponible).");
                host.Progress("Cerrando Riot Client…");
                // Riot ignora el cierre de ventana (se va a la bandeja); por la API sale enseguida y sin forzar.
                string ignored; if (api != null) Log.Write("Cierre por API local: HTTP " + api.Call("POST", "/process-control/v1/process/quit", null, out ignored));
                RiotProcesses.CloseAll();
            }
            if (!String.IsNullOrEmpty(puuid))
            {
                owner = ByPuuid(puuid);
                if (owner == null && accounts.Exists(a => !String.IsNullOrEmpty(a.Puuid) && a.Id == activeId)) Log.Write("La sesión abierta es de una cuenta que no está en Rift Switch: no se guarda.");
                if (owner == null)
                {
                    // Sesión de una cuenta que todavía no conocemos: solo se asocia a la activa si esta no tiene PUUID asignado.
                    var active = ById(activeId);
                    if (active != null && String.IsNullOrEmpty(active.Puuid)) { owner = active; host.SetPuuid(active.Id, puuid); }
                }
            }
            else if (activeId != null) owner = ById(activeId); // Sin identidad disponible: se confía en la última cuenta usada.
            if (owner != null)
            {
                host.Progress("Guardando la sesión de " + owner.Alias + "…");
                try { SessionVault.Save(owner.Id); } catch (Exception ex) { Log.Write("No se pudo guardar la sesión saliente: " + ex.Message); }
            }
            if (clearAfter) { SessionVault.ClearLive(); host.SetActive(null); }
        }

        internal SwitchOutcome Run(Account target)
        {
            Log.Write("=== Cambio a «" + target.Alias + "» ===");
            if (target.Id == activeId && RiotProcesses.AnyRunning())
            {
                var current = LocalApi.TryOpen();
                string inside = current == null ? null : current.AuthorizedPuuid();
                if (inside != null && (inside.Length == 0 || String.IsNullOrEmpty(target.Puuid) || inside == target.Puuid))
                {
                    Log.Write("La cuenta ya tenía la sesión iniciada: no se reinicia Riot.");
                    if (!String.IsNullOrEmpty(target.Game) && !GameStarted(target.Game)()) { host.Progress("Abriendo " + Games.Name(target.Game) + "…"); current.LaunchProduct(target.Game); }
                    else { IntPtr w = RiotClient.FindWindow(riotPath); if (w != IntPtr.Zero) AutoTyper.Focus(w); }
                    return SwitchOutcome.LoggedIn;
                }
            }
            CloseAndSave(false);

            bool restored = false;
            if (SessionVault.Has(target.Id))
            {
                try { SessionVault.Restore(target.Id); restored = true; Log.Write("Sesión guardada restaurada."); }
                catch (Exception ex) { Log.Write("No se pudo restaurar la sesión: " + ex.Message); SessionVault.ClearLive(); }
            }
            else SessionVault.ClearLive();
            host.SetActive(target.Id);

            host.Progress(restored ? "Abriendo Riot con la sesión de " + target.Alias + "…" : "Abriendo Riot Client…");
            var info = new ProcessStartInfo(riotPath) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(riotPath) };
            if (!String.IsNullOrEmpty(target.Game)) info.Arguments = "--launch-product=" + target.Game + " --launch-patchline=live";
            using (Process.Start(info)) { }

            LocalApi api = null;
            if (!Wait(delegate { api = LocalApi.TryOpen(); return api != null && api.Responds(); }, 45000, 500))
                throw new InvalidOperationException("Riot Client tardó demasiado en abrir. Si está actualizándose, esperá a que termine y probá otra vez.");

            string puuid = null;
            // Recién abierto, el cliente tarda unos segundos en validar la sesión restaurada.
            if (restored)
            {
                host.Progress("Comprobando la sesión guardada…");
                Wait(delegate { puuid = SignedIn(api, target); return puuid != null; }, 25000, 400);
                if (puuid == null) Log.Write("La sesión guardada venció o no fue aceptada.");
            }
            // Sin sesión restaurada los archivos quedaron vacíos: no hay nada que esperar.

            if (puuid == null)
            {
                char[] password = null;
                try
                {
                    password = Vault.Read(target.CredentialId);
                    bool waitingCode = false;
                    if (!api.CaptchaRequired())
                    {
                        host.Progress("Ingresando…");
                        var result = api.CredentialLogin(target.Username, password);
                        if (result == LocalApi.LoginResult.Multifactor)
                        {
                            waitingCode = true; Array.Clear(password, 0, password.Length);
                            host.Progress("Riot pidió el código de verificación: escribílo en su ventana…");
                            RiotClient.Open(riotPath);
                            Wait(delegate { puuid = SignedIn(api, target); return puuid != null; }, 180000, 1000);
                        }
                        else if (result == LocalApi.LoginResult.Submitted)
                            Wait(delegate { puuid = SignedIn(api, target); return puuid != null; }, 12000, 1000);
                    }
                    if (puuid == null && autoType && !waitingCode)
                    {
                        host.Progress("Esperando el formulario de Riot…");
                        IntPtr window = IntPtr.Zero;
                        if (Wait(delegate { window = RiotClient.FindWindow(riotPath); return window != IntPtr.Zero; }, 30000, 500))
                        {
                            Thread.Sleep(3500); // La página de ingreso termina de cargar después de que aparece la ventana.
                            if (SignedIn(api, target) == null)
                            {
                                host.Progress("Escribiendo usuario y contraseña… no toques el teclado.");
                                window = RiotClient.FindWindow(riotPath);
                                if (window != IntPtr.Zero)
                                {
                                    AutoTyper.Login(window, target.Username, password);
                                    Array.Clear(password, 0, password.Length);
                                    host.Progress("Si Riot pide captcha o código, completalo en su ventana…");
                                    Wait(delegate { puuid = SignedIn(api, target); return puuid != null; }, 120000, 1000);
                                }
                            }
                            else puuid = SignedIn(api, target);
                        }
                        else Log.Write("No apareció la ventana de Riot Client para escribir.");
                    }
                }
                catch (OperationCanceledException ex) { Log.Write(ex.Message); host.Progress(ex.Message); }
                finally { if (password != null) Array.Clear(password, 0, password.Length); }
            }

            if (puuid == null) { Log.Write("Hace falta ingreso manual."); return SwitchOutcome.NeedsManual; }

            if (puuid.Length > 0)
            {
                var other = ByPuuid(puuid);
                if (other != null && other.Id != target.Id)
                    Log.Write("Aviso: la sesión pertenece a «" + other.Alias + "», no a «" + target.Alias + "».");
                if (other == null || other.Id == target.Id) host.SetPuuid(target.Id, puuid);
            }

            if (!String.IsNullOrEmpty(target.Game))
            {
                host.Progress("Abriendo " + Games.Name(target.Game) + "…");
                // Si el ingreso fue posterior al arranque, Riot ignora --launch-product: se pulsa "Jugar" por la API.
                bool started = Wait(GameStarted(target.Game), 8000, 500);
                if (!started) { api.LaunchProduct(target.Game); }
            }

            // Riot escribe el token persistente unos segundos después de ingresar.
            if (Wait(SessionVault.LiveHasToken, 20000, 1000))
            {
                try { SessionVault.Save(target.Id); } catch (Exception ex) { Log.Write("No se pudo guardar la sesión: " + ex.Message); }
            }
            else Log.Write("Riot no guardó un token persistente: marcá «Mantener sesión iniciada» en el formulario.");
            Log.Write("Listo: «" + target.Alias + "» con sesión iniciada.");
            return SwitchOutcome.LoggedIn;
        }

        static Func<bool> GameStarted(string game)
        {
            return delegate
            {
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        string n = p.ProcessName;
                        if (game == Games.League && n.StartsWith("LeagueClient", StringComparison.OrdinalIgnoreCase)) return true;
                        if (game == Games.Valorant && n.StartsWith("VALORANT", StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
                return false;
            };
        }
    }
}
