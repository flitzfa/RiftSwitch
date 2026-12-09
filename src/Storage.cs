using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Xml;
using System.Xml.Serialization;

namespace RiftSwitch
{
    public sealed class Account
    {
        public string Id { get; set; }
        public string CredentialId { get; set; }
        public string Alias { get; set; }
        public string Username { get; set; }
        public bool StaySignedIn { get; set; }
        /// <summary>Producto a abrir tras ingresar: "", "league_of_legends" o "valorant".</summary>
        public string Game { get; set; }
        /// <summary>Identificador público (PUUID) aprendido tras un ingreso; sirve para no mezclar sesiones.</summary>
        public string Puuid { get; set; }
        public override string ToString() { return Alias + " — " + Username; }
    }

    public sealed class Settings
    {
        public int Version { get; set; }
        public string RiotPath { get; set; }
        /// <summary>Cuenta cuya sesión está ahora en los archivos de Riot Client.</summary>
        public string ActiveAccountId { get; set; }
        public bool DisableAutoType { get; set; }
        public bool SkipLeagueCloseConfirm { get; set; }
        /// <summary>Orden de la lista: 0 = manual, 1 = SoloQ, 2 = Flex, 3 = nivel.</summary>
        public int SortMode { get; set; }
        /// <summary>Filtro de liga: "" = todas, "UNRANKED" o un tier de Riot (GOLD, PLATINUM…).</summary>
        public string TierFilter { get; set; }
        /// <summary>Tamaño de la ventana principal al cerrarla (0 = usar el inicial).</summary>
        public int WindowWidth { get; set; }
        public int WindowHeight { get; set; }
        public bool WindowMaximized { get; set; }
        public bool DarkTheme { get; set; }
        public List<Account> Accounts { get; set; }
        public Settings() { Version = 2; Accounts = new List<Account>(); }
    }

    internal static class Games
    {
        internal const string League = "league_of_legends", Valorant = "valorant";
        internal static bool IsValid(string game) { return String.IsNullOrEmpty(game) || game == League || game == Valorant; }
        internal static string Name(string game)
        {
            if (game == League) return "League of Legends";
            if (game == Valorant) return "VALORANT";
            return "Solo Riot Client";
        }
        internal static string Short(string game) { return game == League ? "LoL" : game == Valorant ? "VALORANT" : ""; }
    }

    internal sealed class Store
    {
        internal readonly string FilePath;
        internal Settings Data;
        internal Store(string folder)
        {
            Directory.CreateDirectory(folder);
            FilePath = Path.Combine(folder, "accounts.xml");
            Data = Load(FilePath);
        }
        internal static Settings Load(string path)
        {
            if (!File.Exists(path)) return new Settings();
            var config = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1048576 };
            using (var reader = XmlReader.Create(path, config))
            {
                var data = (Settings)new XmlSerializer(typeof(Settings)).Deserialize(reader);
                Validate(data);
                return data;
            }
        }
        internal static void Validate(Settings data)
        {
            if (data == null || (data.Version != 1 && data.Version != 2) || data.Accounts == null || data.Accounts.Count > 1000)
                throw new InvalidDataException("Formato de cuentas incompatible.");
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var credentials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in data.Accounts)
            {
                Guid id;
                if (a == null || !Guid.TryParseExact(a.Id, "N", out id) || !ids.Add(a.Id) ||
                    !Guid.TryParseExact(a.CredentialId, "N", out id) || !credentials.Add(a.CredentialId) ||
                    String.IsNullOrWhiteSpace(a.Alias) || a.Alias.Length > 60 ||
                    String.IsNullOrWhiteSpace(a.Username) || a.Username.Length > 200 ||
                    !Games.IsValid(a.Game) || (a.Puuid != null && a.Puuid.Length > 100))
                    throw new InvalidDataException("Hay una cuenta inválida en el archivo local.");
            }
        }
        internal void Save()
        {
            Validate(Data);
            Data.Version = 2;
            string temp = FilePath + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    new XmlSerializer(typeof(Settings)).Serialize(file, Data);
                    file.Flush(true);
                }
                if (File.Exists(FilePath)) File.Replace(temp, FilePath, FilePath + ".bak");
                else File.Move(temp, FilePath);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        // New secrets get a new target: a failed metadata write cannot overwrite a working password.
        internal string Put(Account previous, Account next, char[] password)
        {
            string newKey = null;
            int index = previous == null ? Data.Accounts.Count : Data.Accounts.IndexOf(previous);
            if (previous == null && Data.Accounts.Count >= 1000) throw new InvalidOperationException("Límite: 1000 cuentas.");
            if (password != null)
            {
                newKey = Guid.NewGuid().ToString("N");
                Vault.Write(newKey, password);
                next.CredentialId = newKey;
            }
            else if (previous != null) next.CredentialId = previous.CredentialId;
            else throw new InvalidOperationException("Ingresá una contraseña.");
            if (previous == null) Data.Accounts.Add(next); else Data.Accounts[index] = next;
            try { Save(); }
            catch
            {
                if (previous == null) Data.Accounts.Remove(next); else Data.Accounts[index] = previous;
                if (newKey != null) { try { Vault.Delete(newKey); } catch { } }
                throw;
            }
            if (previous != null && newKey != null)
            {
                try { Vault.Delete(previous.CredentialId); }
                catch { return "Cuenta guardada. Quedó una credencial anterior: eliminála desde Credenciales > Limpiar huérfanas."; }
            }
            return "Cuenta guardada en este equipo.";
        }
        internal void Remove(Account account)
        {
            int index = Data.Accounts.IndexOf(account);
            Data.Accounts.RemoveAt(index);
            try { Save(); } catch { Data.Accounts.Insert(index, account); throw; }
            try { Vault.Delete(account.CredentialId); }
            catch
            {
                // Keep the reference when possible so the user can retry the deletion.
                Data.Accounts.Insert(index, account);
                Save();
                throw new IOException("No se pudo eliminar la credencial de Windows. Volvé a intentarlo.");
            }
        }
        internal void Move(Account account, int delta)
        {
            int old = Data.Accounts.IndexOf(account), next = old + delta;
            if (old < 0 || next < 0 || next >= Data.Accounts.Count) return;
            Data.Accounts.RemoveAt(old); Data.Accounts.Insert(next, account);
            try { Save(); }
            catch { Data.Accounts.RemoveAt(next); Data.Accounts.Insert(old, account); throw; }
        }
    }

    internal static class Vault
    {
        internal const string Prefix = "RiftSwitch/account/";
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Credential
        {
            public uint Flags, Type;
            public string TargetName, Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint BlobSize;
            public IntPtr Blob;
            public uint Persist, AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias, UserName;
        }
        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredWrite(ref Credential credential, uint flags);
        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredDelete(string target, uint type, uint flags);
        [DllImport("advapi32.dll", EntryPoint = "CredEnumerateW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredEnumerate(string filter, uint flags, out uint count, out IntPtr credentials);
        [DllImport("advapi32.dll")] static extern void CredFree(IntPtr buffer);
        static string Target(string id)
        {
            Guid parsed;
            if (!Guid.TryParseExact(id, "N", out parsed)) throw new ArgumentException("Identificador inválido.");
            return Prefix + parsed.ToString("N");
        }
        internal static void Zero(IntPtr p, int bytes) { for (int i = 0; i < bytes; i++) Marshal.WriteByte(p, i, 0); }
        internal static void Write(string id, char[] password)
        {
            if (password == null || password.Length == 0 || password.Length > 1280)
                throw new ArgumentException("La contraseña debe tener entre 1 y 1280 caracteres.");
            IntPtr p = Marshal.AllocHGlobal(password.Length * 2);
            try
            {
                Marshal.Copy(password, 0, p, password.Length);
                var c = new Credential { Type = 1, TargetName = Target(id), BlobSize = (uint)password.Length * 2,
                    Blob = p, Persist = 2, UserName = "RiftSwitch", Comment = "Rift Switch: cuenta local" };
                if (!CredWrite(ref c, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally { Zero(p, password.Length * 2); Marshal.FreeHGlobal(p); }
        }
        internal static char[] Read(string id)
        {
            IntPtr ptr;
            if (!CredRead(Target(id), 1, 0, out ptr))
            {
                int error = Marshal.GetLastWin32Error();
                if (error == 1168) throw new InvalidOperationException("No está la contraseña en este usuario de Windows. Editá la cuenta y guardála nuevamente.");
                throw new Win32Exception(error);
            }
            try
            {
                var c = (Credential)Marshal.PtrToStructure(ptr, typeof(Credential));
                try
                {
                    if (c.BlobSize == 0 || c.BlobSize > 2560 || c.BlobSize % 2 != 0) throw new InvalidDataException("Credencial inválida.");
                    char[] result = new char[c.BlobSize / 2];
                    Marshal.Copy(c.Blob, result, 0, result.Length);
                    return result;
                }
                finally { if (c.Blob != IntPtr.Zero) Zero(c.Blob, (int)c.BlobSize); }
            }
            finally { CredFree(ptr); }
        }
        internal static void Delete(string id)
        {
            if (!CredDelete(Target(id), 1, 0))
            {
                int error = Marshal.GetLastWin32Error();
                if (error != 1168) throw new Win32Exception(error);
            }
        }
        internal static List<string> OwnIds()
        {
            uint count; IntPtr ptr;
            var ids = new List<string>();
            if (!CredEnumerate(Prefix + "*", 0, out count, out ptr))
            {
                int error = Marshal.GetLastWin32Error();
                if (error == 1168) return ids;
                throw new Win32Exception(error);
            }
            try
            {
                for (int i = 0; i < count; i++)
                {
                    var c = (Credential)Marshal.PtrToStructure(Marshal.ReadIntPtr(ptr, i * IntPtr.Size), typeof(Credential));
                    if (c.Blob != IntPtr.Zero) Zero(c.Blob, (int)c.BlobSize);
                    Guid g;
                    if (c.TargetName.StartsWith(Prefix, StringComparison.Ordinal) && Guid.TryParseExact(c.TargetName.Substring(Prefix.Length), "N", out g))
                        ids.Add(g.ToString("N"));
                }
            }
            finally { CredFree(ptr); }
            return ids;
        }
    }
}
