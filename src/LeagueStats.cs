using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Xml;
using System.Xml.Serialization;

namespace RiftSwitch
{
    public sealed class RankInfo
    {
        public string Tier { get; set; }
        public string Division { get; set; }
        public int Lp { get; set; }
        public int Wins { get; set; }
        public int Losses { get; set; }
        public string PreviousTier { get; set; }
        public string PreviousDivision { get; set; }
        [XmlIgnore] public bool Ranked { get { return LeagueText.IsRanked(Tier); } }
        [XmlIgnore] public int Games { get { return Wins + Losses; } }
    }

    public sealed class ChampionMastery
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public int Level { get; set; }
        public int Points { get; set; }
    }

    /// <summary>Foto de los datos de una cuenta de LoL, tomada del cliente local la última vez que se abrió con ella.</summary>
    public sealed class AccountStats
    {
        public string AccountId { get; set; }
        public string Puuid { get; set; }
        public string GameName { get; set; }
        public string TagLine { get; set; }
        public string Region { get; set; }
        public int Level { get; set; }
        public int LevelProgress { get; set; }
        public int IconId { get; set; }
        public RankInfo Solo { get; set; }
        public RankInfo Flex { get; set; }
        public int BlueEssence { get; set; }
        public int Rp { get; set; }
        public int HonorLevel { get; set; }
        public int RecentWins { get; set; }
        public int RecentLosses { get; set; }
        /// <summary>Últimas partidas de la más reciente a la más vieja: V = victoria, D = derrota.</summary>
        public string RecentForm { get; set; }
        public List<ChampionMastery> TopChampions { get; set; }
        public DateTime Updated { get; set; }
        public AccountStats() { TopChampions = new List<ChampionMastery>(); BlueEssence = -1; Rp = -1; HonorLevel = -1; }
        [XmlIgnore] public string RiotId { get { return String.IsNullOrEmpty(GameName) ? null : GameName + (String.IsNullOrEmpty(TagLine) ? "" : "#" + TagLine); } }
    }

    public sealed class StatsFile
    {
        public int Version { get; set; }
        public List<AccountStats> Accounts { get; set; }
        public StatsFile() { Version = 1; Accounts = new List<AccountStats>(); }
    }

    /// <summary>stats.xml junto a accounts.xml. Si se daña, se empieza de cero: son datos que se vuelven a leer.</summary>
    internal sealed class StatsStore
    {
        readonly string path;
        readonly Dictionary<string, AccountStats> byAccount = new Dictionary<string, AccountStats>(StringComparer.OrdinalIgnoreCase);
        internal StatsStore(string folder)
        {
            path = Path.Combine(folder, "stats.xml");
            try
            {
                if (!File.Exists(path)) return;
                var config = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4194304 };
                using (var reader = XmlReader.Create(path, config))
                {
                    var file = (StatsFile)new XmlSerializer(typeof(StatsFile)).Deserialize(reader);
                    if (file != null && file.Accounts != null)
                        foreach (var s in file.Accounts) if (s != null && !String.IsNullOrEmpty(s.AccountId)) byAccount[s.AccountId] = s;
                }
            }
            catch (Exception ex) { Log.Write("stats.xml ilegible, se ignora: " + ex.Message); byAccount.Clear(); }
        }
        internal AccountStats Get(string accountId)
        {
            AccountStats s;
            return accountId != null && byAccount.TryGetValue(accountId, out s) ? s : null;
        }
        internal void Put(AccountStats stats) { byAccount[stats.AccountId] = stats; Save(); }
        internal void Remove(string accountId) { if (byAccount.Remove(accountId)) Save(); }
        void Save()
        {
            string temp = path + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                    new XmlSerializer(typeof(StatsFile)).Serialize(file, new StatsFile { Accounts = byAccount.Values.ToList() });
                if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
            }
            catch (Exception ex) { Log.Write("No se pudo guardar stats.xml: " + ex.Message); }
            finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
        }
    }

    /// <summary>Textos y colores de los rangos.</summary>
    internal static class LeagueText
    {
        static readonly string[] Tiers = { "IRON", "BRONZE", "SILVER", "GOLD", "PLATINUM", "EMERALD", "DIAMOND", "MASTER", "GRANDMASTER", "CHALLENGER" };
        static readonly string[] Names = { "Hierro", "Bronce", "Plata", "Oro", "Platino", "Esmeralda", "Diamante", "Maestro", "Gran Maestro", "Retador" };
        internal static string[] TierKeys { get { return (string[])Tiers.Clone(); } }
        internal static string TierName(string tier) { int i = Index(tier); return i < 0 ? "Sin clasificar" : Names[i]; }
        /// <summary>Valor para ordenar: liga, división y LP. -1 sin clasificar.</summary>
        internal static int Score(RankInfo r)
        {
            if (r == null || !r.Ranked) return -1;
            int division = Array.IndexOf(new[] { "IV", "III", "II", "I" }, (r.Division ?? "").ToUpperInvariant());
            return Index(r.Tier) * 100000 + Math.Max(0, division) * 10000 + Math.Max(0, Math.Min(9999, r.Lp));
        }
        internal static bool IsRanked(string tier) { return !String.IsNullOrEmpty(tier) && Array.IndexOf(Tiers, tier.ToUpperInvariant()) >= 0; }
        internal static int Index(string tier) { return tier == null ? -1 : Array.IndexOf(Tiers, tier.ToUpperInvariant()); }
        internal static string Tier(string tier, string division)
        {
            int i = Index(tier);
            if (i < 0) return "Sin clasificar";
            bool apex = i >= 7 || String.IsNullOrEmpty(division) || division == "NA";
            return apex ? Names[i] : Names[i] + " " + division;
        }
        internal static string Rank(RankInfo r)
        {
            if (r == null || !r.Ranked) return "Sin clasificar";
            return Tier(r.Tier, r.Division) + "  " + r.Lp + " LP";
        }
        /// <summary>Color de cada liga, adaptado para leerse bien sobre el tema claro u oscuro.</summary>
        internal static System.Drawing.Color Color(string tier) { return Color(tier, false); }
        internal static System.Drawing.Color Color(string tier, bool dark)
        {
            if (dark)
            {
                switch (Index(tier))
                {
                    case 0: return System.Drawing.Color.FromArgb(182, 168, 160);
                    case 1: return System.Drawing.Color.FromArgb(228, 158, 118);
                    case 2: return System.Drawing.Color.FromArgb(166, 188, 206);
                    case 3: return System.Drawing.Color.FromArgb(245, 200, 96);
                    case 4: return System.Drawing.Color.FromArgb(92, 214, 204);
                    case 5: return System.Drawing.Color.FromArgb(88, 224, 156);
                    case 6: return System.Drawing.Color.FromArgb(138, 168, 255);
                    case 7: return System.Drawing.Color.FromArgb(212, 148, 248);
                    case 8: return System.Drawing.Color.FromArgb(255, 132, 122);
                    case 9: return System.Drawing.Color.FromArgb(255, 214, 102);
                    default: return System.Drawing.Color.FromArgb(156, 152, 172);
                }
            }
            switch (Index(tier))
            {
                case 0: return System.Drawing.Color.FromArgb(110, 96, 88);
                case 1: return System.Drawing.Color.FromArgb(150, 88, 52);
                case 2: return System.Drawing.Color.FromArgb(92, 110, 124);
                case 3: return System.Drawing.Color.FromArgb(166, 122, 28);
                case 4: return System.Drawing.Color.FromArgb(26, 128, 120);
                case 5: return System.Drawing.Color.FromArgb(28, 136, 84);
                case 6: return System.Drawing.Color.FromArgb(62, 92, 192);
                case 7: return System.Drawing.Color.FromArgb(138, 63, 176);
                case 8: return System.Drawing.Color.FromArgb(184, 57, 47);
                case 9: return System.Drawing.Color.FromArgb(176, 130, 20);
                default: return System.Drawing.Color.FromArgb(140, 138, 154);
            }
        }
        internal static string Ago(DateTime when)
        {
            if (when == DateTime.MinValue) return "";
            var span = DateTime.Now - when;
            if (span.TotalMinutes < 2) return "recién";
            if (span.TotalMinutes < 60) return "hace " + (int)span.TotalMinutes + " min";
            if (span.TotalHours < 24) return "hace " + (int)span.TotalHours + " h";
            if (span.TotalDays < 2) return "ayer";
            if (span.TotalDays < 30) return "hace " + (int)span.TotalDays + " días";
            return when.ToString("d/M/yyyy");
        }
        /// <summary>Región del cliente (LA2, NA1…) a la que usa OP.GG.</summary>
        internal static string OpggRegion(string region)
        {
            if (String.IsNullOrEmpty(region)) return null;
            string r = region.ToUpperInvariant();
            var map = new Dictionary<string, string> {
                { "LA2", "las" }, { "LA1", "lan" }, { "NA1", "na" }, { "NA", "na" }, { "BR1", "br" }, { "BR", "br" }, { "EUW1", "euw" }, { "EUW", "euw" },
                { "EUN1", "eune" }, { "EUNE", "eune" }, { "KR", "kr" }, { "JP1", "jp" }, { "JP", "jp" }, { "OC1", "oce" }, { "OCE", "oce" },
                { "TR1", "tr" }, { "TR", "tr" }, { "RU", "ru" }, { "ME1", "me" }, { "SG2", "sg" }, { "TW2", "tw" }, { "VN2", "vn" }, { "PH2", "ph" }, { "TH2", "th" },
                { "LAS", "las" }, { "LAN", "lan" } };
            string value;
            return map.TryGetValue(r, out value) ? value : region.ToLowerInvariant();
        }
        internal static string RegionName(string region)
        {
            string o = OpggRegion(region);
            return o == null ? "" : o.ToUpperInvariant();
        }
        internal static string OpggUrl(AccountStats s)
        {
            string region = s == null ? null : OpggRegion(s.Region);
            if (region == null || String.IsNullOrEmpty(s.GameName)) return null;
            return "https://www.op.gg/summoners/" + region + "/" + Uri.EscapeDataString(s.GameName) + "-" + Uri.EscapeDataString(s.TagLine ?? "");
        }
    }

    /// <summary>Lee los datos de la cuenta abierta en el cliente de LoL a través de su API local (127.0.0.1).</summary>
    internal static class LeagueStats
    {
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint rights, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        static Dictionary<int, string> championNames;

        /// <summary>Carpeta de LoL según el proceso del cliente abierto (sin leer su memoria).</summary>
        static string LeagueFolder()
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string n = p.ProcessName;
                    if (!n.Equals("LeagueClientUx", StringComparison.OrdinalIgnoreCase) && !n.Equals("LeagueClient", StringComparison.OrdinalIgnoreCase)) continue;
                    IntPtr h = OpenProcess(0x1000, false, p.Id);
                    if (h == IntPtr.Zero) continue;
                    try
                    {
                        int size = 32768; var buffer = new StringBuilder(size);
                        if (QueryFullProcessImageName(h, 0, buffer, ref size)) return Path.GetDirectoryName(buffer.ToString());
                    }
                    finally { CloseHandle(h); }
                }
                catch { }
                finally { p.Dispose(); }
            }
            return null;
        }
        internal static LocalApi Open()
        {
            string folder = LeagueFolder();
            if (folder == null) return null;
            return LocalApi.FromLockfile(Path.Combine(folder, "lockfile"));
        }

        static Dictionary<string, object> Obj(object o) { return o as Dictionary<string, object>; }
        static object Get(Dictionary<string, object> d, string key) { object v; return d != null && d.TryGetValue(key, out v) ? v : null; }
        static string Str(Dictionary<string, object> d, string key) { var v = Get(d, key); return v == null ? null : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture); }
        static int Int(Dictionary<string, object> d, string key, int fallback)
        {
            var v = Get(d, key);
            try { return v == null ? fallback : Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return fallback; }
        }
        static object Parse(string json) { try { return String.IsNullOrEmpty(json) ? null : Json.DeserializeObject(json); } catch { return null; } }

        internal static bool ParseSummoner(string json, AccountStats s)
        {
            var d = Obj(Parse(json));
            if (d == null || Str(d, "puuid") == null) return false;
            s.Puuid = Str(d, "puuid");
            s.GameName = Str(d, "gameName") ?? Str(d, "displayName");
            s.TagLine = Str(d, "tagLine");
            s.Level = Int(d, "summonerLevel", 0);
            s.LevelProgress = Math.Max(0, Math.Min(100, Int(d, "percentCompleteForNextLevel", 0)));
            s.IconId = Int(d, "profileIconId", 0);
            return true;
        }
        static RankInfo Rank(Dictionary<string, object> q)
        {
            if (q == null) return new RankInfo();
            return new RankInfo {
                Tier = Str(q, "tier"), Division = Str(q, "division"), Lp = Int(q, "leaguePoints", 0),
                Wins = Int(q, "wins", 0), Losses = Int(q, "losses", 0),
                PreviousTier = Str(q, "previousSeasonEndTier") ?? Str(q, "previousSeasonHighestTier"),
                PreviousDivision = Str(q, "previousSeasonEndDivision") ?? Str(q, "previousSeasonHighestDivision") };
        }
        internal static void ParseRanked(string json, AccountStats s)
        {
            var d = Obj(Parse(json));
            var map = Obj(Get(d, "queueMap"));
            Dictionary<string, object> solo = Obj(Get(map, "RANKED_SOLO_5x5")), flex = Obj(Get(map, "RANKED_FLEX_SR"));
            var list = Get(d, "queues") as IEnumerable;
            if (list != null)
                foreach (var item in list)
                {
                    var q = Obj(item); string type = Str(q, "queueType");
                    if (type == "RANKED_SOLO_5x5" && solo == null) solo = q;
                    if (type == "RANKED_FLEX_SR" && flex == null) flex = q;
                }
            s.Solo = Rank(solo); s.Flex = Rank(flex);
        }
        internal static void ParseWallet(string json, AccountStats s)
        {
            var d = Obj(Parse(json));
            if (d == null) return;
            int be = Int(d, "lol_blue_essence", Int(d, "ip", -1)), rp = Int(d, "RP", Int(d, "rp", -1));
            if (be >= 0) s.BlueEssence = be;
            if (rp >= 0) s.Rp = rp;
        }
        internal static void ParseMatches(string json, AccountStats s)
        {
            var games = Get(Obj(Get(Obj(Parse(json)), "games")), "games") as IEnumerable;
            if (games == null) return;
            var results = new List<KeyValuePair<long, bool>>();
            foreach (var g in games)
            {
                var participants = Get(Obj(g), "participants") as IEnumerable;
                if (participants == null) continue;
                long created = 0;
                try { var c = Get(Obj(g), "gameCreation"); if (c != null) created = Convert.ToInt64(c, System.Globalization.CultureInfo.InvariantCulture); } catch { }
                foreach (var p in participants)
                {
                    var stats = Obj(Get(Obj(p), "stats"));
                    var win = Get(stats, "win");
                    if (win is bool) results.Add(new KeyValuePair<long, bool>(created, (bool)win));
                    break; // El historial propio trae al jugador como primer participante.
                }
            }
            // La más reciente primero (si la fecha no viene, se respeta el orden recibido).
            var ordered = results.Select((r, i) => new { r, i }).OrderByDescending(x => x.r.Key).ThenBy(x => x.i).Take(10).Select(x => x.r.Value).ToList();
            s.RecentWins = ordered.Count(w => w); s.RecentLosses = ordered.Count(w => !w);
            s.RecentForm = new string(ordered.Select(w => w ? 'V' : 'D').ToArray());
        }
        internal static void ParseMastery(string json, Dictionary<int, string> names, AccountStats s)
        {
            var list = Parse(json) as IEnumerable;
            if (list == null) return;
            var all = new List<ChampionMastery>();
            foreach (var item in list)
            {
                var d = Obj(item); if (d == null) continue;
                int id = Int(d, "championId", -1); string name;
                all.Add(new ChampionMastery { Id = id, Name = names != null && names.TryGetValue(id, out name) ? name : "Campeón " + id, Level = Int(d, "championLevel", 0), Points = Int(d, "championPoints", 0) });
            }
            s.TopChampions = all.OrderByDescending(c => c.Points).Take(3).ToList();
        }
        internal static Dictionary<int, string> ParseChampionNames(string json)
        {
            var result = new Dictionary<int, string>();
            var list = Parse(json) as IEnumerable;
            if (list == null) return result;
            foreach (var item in list)
            {
                var d = Obj(item); int id = Int(d, "id", -1); string name = Str(d, "name");
                if (id > 0 && !String.IsNullOrEmpty(name)) result[id] = name;
            }
            return result;
        }

        /// <summary>Nombre de campeón → número, del cliente abierto o de CommunityDragon.</summary>
        internal static Dictionary<string, int> ChampionIdsByName(LocalApi lcu)
        {
            string r = null;
            if (lcu != null && lcu.Call("GET", "/lol-game-data/assets/v1/champion-summary.json", null, out r) != 200) r = null;
            if (r == null) r = System.Text.Encoding.UTF8.GetString(EmblemCache.Http("https://raw.communitydragon.org/latest/plugins/rcp-be-lol-game-data/global/default/v1/champion-summary.json"));
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in ParseChampionNames(r)) result[kv.Value] = kv.Key;
            return result;
        }

        /// <summary>Datos de la cuenta abierta en el cliente de LoL, o null si el cliente no está listo.</summary>
        internal static AccountStats Collect(LocalApi lcu)
        {
            string r;
            var s = new AccountStats { Updated = DateTime.Now };
            if (lcu.Call("GET", "/lol-summoner/v1/current-summoner", null, out r) != 200 || !ParseSummoner(r, s)) return null;
            if (lcu.Call("GET", "/lol-ranked/v1/current-ranked-stats", null, out r) == 200) ParseRanked(r, s);
            if (lcu.Call("GET", "/riotclient/region-locale", null, out r) == 200)
            {
                var d = Obj(Parse(r));
                s.Region = Str(d, "region") ?? Str(d, "webRegion");
            }
            if (lcu.Call("GET", "/lol-inventory/v1/wallet?currencyTypes=" + Uri.EscapeDataString("[\"RP\",\"lol_blue_essence\"]"), null, out r) == 200) ParseWallet(r, s);
            if (s.BlueEssence < 0 && lcu.Call("GET", "/lol-store/v1/wallet", null, out r) == 200) ParseWallet(r, s);
            if (lcu.Call("GET", "/lol-honor-v2/v1/profile", null, out r) == 200) s.HonorLevel = Int(Obj(Parse(r)), "honorLevel", -1);
            if (lcu.Call("GET", "/lol-match-history/v1/products/lol/current-summoner/matches?begIndex=0&endIndex=10", null, out r) == 200) ParseMatches(r, s);
            if (championNames == null || championNames.Count == 0)
                if (lcu.Call("GET", "/lol-game-data/assets/v1/champion-summary.json", null, out r) == 200) championNames = ParseChampionNames(r);
            if (lcu.Call("GET", "/lol-champion-mastery/v1/local-player/champion-mastery", null, out r) == 200) ParseMastery(r, championNames, s);
            Log.Write("Datos de LoL leídos: nivel " + s.Level + ", solo " + LeagueText.Rank(s.Solo) + ", flex " + LeagueText.Rank(s.Flex) + ".");
            return s;
        }
    }
}

namespace RiftSwitch
{
    /// <summary>
    /// Íconos de invocador guardados en %LOCALAPPDATA%\RiftSwitch\icons. Se toman del cliente de LoL si está abierto,
    /// o del CDN oficial de Riot (Data Dragon). Solo viaja el número de ícono, nunca datos de la cuenta.
    /// </summary>
    internal static class IconCache
    {
        static readonly object gate = new object();
        static readonly Dictionary<int, System.Drawing.Image> memory = new Dictionary<int, System.Drawing.Image>();
        static readonly HashSet<int> failed = new HashSet<int>();
        static string ddragonVersion;
        internal static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Path.Combine("RiftSwitch", "icons"));
        static string FileFor(int id) { return Path.Combine(Folder, id + ".png"); }

        /// <summary>Imagen ya descargada, o null. No hace red: se puede llamar al dibujar.</summary>
        internal static System.Drawing.Image Get(int id)
        {
            if (id <= 0) return null;
            lock (gate)
            {
                System.Drawing.Image img;
                if (memory.TryGetValue(id, out img)) return img;
                string path = FileFor(id);
                if (!File.Exists(path)) return null;
                try
                {
                    // Copia en memoria: el archivo no queda bloqueado.
                    using (var ms = new MemoryStream(File.ReadAllBytes(path)))
                    using (var loaded = System.Drawing.Image.FromStream(ms)) img = new System.Drawing.Bitmap(loaded);
                    memory[id] = img; return img;
                }
                catch { try { File.Delete(path); } catch { } return null; }
            }
        }
        internal static bool Has(int id) { return id > 0 && File.Exists(FileFor(id)); }
        static bool Save(int id, byte[] data)
        {
            if (data == null || data.Length < 100) return false;
            try
            {
                using (var ms = new MemoryStream(data))
                using (var img = System.Drawing.Image.FromStream(ms))
                {
                    Directory.CreateDirectory(Folder);
                    img.Save(FileFor(id), System.Drawing.Imaging.ImageFormat.Png);
                }
                return true;
            }
            catch { return false; }
        }
        /// <summary>Desde el cliente de LoL abierto (sin internet).</summary>
        internal static bool FromClient(LocalApi lcu, int id)
        {
            if (id <= 0 || Has(id) || lcu == null) return Has(id);
            byte[] data = lcu.Download("/lol-game-data/assets/v1/profile-icons/" + id + ".jpg");
            bool ok = Save(id, data);
            if (ok) Log.Write("Ícono " + id + " guardado desde el cliente de LoL.");
            return ok;
        }
        /// <summary>Desde Data Dragon, el CDN público de Riot.</summary>
        internal static bool FromDataDragon(int id)
        {
            if (id <= 0 || Has(id)) return Has(id);
            lock (gate) { if (failed.Contains(id)) return false; }
            try
            {
                if (ddragonVersion == null)
                {
                    string versions = Encoding.UTF8.GetString(Http("https://ddragon.leagueoflegends.com/api/versions.json"));
                    var m = System.Text.RegularExpressions.Regex.Match(versions, "\"([0-9]+\\.[0-9]+\\.[0-9]+)\"");
                    if (!m.Success) return false;
                    ddragonVersion = m.Groups[1].Value;
                }
                bool ok = Save(id, Http("https://ddragon.leagueoflegends.com/cdn/" + ddragonVersion + "/img/profileicon/" + id + ".png"));
                if (ok) Log.Write("Ícono " + id + " descargado de Data Dragon.");
                else lock (gate) failed.Add(id);
                return ok;
            }
            catch (Exception ex)
            {
                lock (gate) failed.Add(id);
                Log.Write("No se pudo descargar el ícono " + id + ": " + ex.Message);
                return false;
            }
        }
        static byte[] Http(string url)
        {
            try { System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12; } catch { }
            var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
            request.Timeout = 10000; request.ReadWriteTimeout = 10000; request.UserAgent = "RiftSwitch";
            using (var response = request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                stream.CopyTo(ms);
                if (ms.Length > 2 * 1024 * 1024) throw new InvalidDataException("Respuesta demasiado grande.");
                return ms.ToArray();
            }
        }
    }
}

namespace RiftSwitch
{
    /// <summary>
    /// Emblemas de liga (Hierro…Retador) tomados de los archivos del cliente de LoL: del propio cliente si está
    /// abierto o de CommunityDragon (espejo público de esos archivos). Se recortan al emblema, se achican a 96×96
    /// y quedan en %LOCALAPPDATA%\RiftSwitch\icons\emblems. No viaja ningún dato de las cuentas.
    /// </summary>
    internal static class EmblemCache
    {
        static readonly object gate = new object();
        static readonly Dictionary<string, System.Drawing.Image> memory = new Dictionary<string, System.Drawing.Image>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static string Folder { get { return Path.Combine(IconCache.Folder, "emblems"); } }
        static string FileFor(string tier) { return Path.Combine(Folder, tier.ToLowerInvariant() + ".png"); }

        /// <summary>Emblema ya guardado de la liga, o null. No hace red.</summary>
        internal static System.Drawing.Image Get(string tier)
        {
            if (!LeagueText.IsRanked(tier)) return null;
            lock (gate)
            {
                System.Drawing.Image img;
                if (memory.TryGetValue(tier, out img)) return img;
                string path = FileFor(tier);
                if (!File.Exists(path)) return null;
                try
                {
                    using (var ms = new MemoryStream(File.ReadAllBytes(path)))
                    using (var loaded = System.Drawing.Image.FromStream(ms)) img = new System.Drawing.Bitmap(loaded);
                    memory[tier] = img; return img;
                }
                catch { try { File.Delete(path); } catch { } return null; }
            }
        }
        internal static bool Missing() { foreach (string t in LeagueText.TierKeys) if (!File.Exists(FileFor(t))) return true; return false; }

        /// <summary>Baja los emblemas que falten. Devuelve cuántos guardó.</summary>
        internal static int FetchAll(LocalApi lcu)
        {
            int saved = 0;
            foreach (string tier in LeagueText.TierKeys)
            {
                if (File.Exists(FileFor(tier))) continue;
                lock (gate) { if (failed.Contains(tier)) continue; }
                string name = "emblem-" + tier.ToLowerInvariant() + ".png";
                byte[] data = lcu == null ? null : lcu.Download("/fe/lol-static-assets/images/ranked-emblem/" + name);
                if (!SaveTrimmed(FileFor(tier), data))
                {
                    try { data = Http("https://raw.communitydragon.org/latest/plugins/rcp-fe-lol-static-assets/global/default/images/ranked-emblem/" + name); }
                    catch (Exception ex) { Log.Write("No se pudo descargar el emblema " + tier + ": " + ex.Message); data = null; }
                    if (!SaveTrimmed(FileFor(tier), data)) { lock (gate) failed.Add(tier); continue; }
                }
                saved++;
            }
            if (saved > 0) Log.Write("Emblemas de liga guardados: " + saved + ".");
            return saved;
        }
        /// <summary>Recorta los bordes transparentes, centra en un cuadrado y achica a 96×96.</summary>
        internal static bool SaveTrimmed(string target, byte[] data)
        {
            if (data == null || data.Length < 100) return false;
            try
            {
                using (var ms = new MemoryStream(data))
                using (var src = new System.Drawing.Bitmap(ms))
                {
                    var box = Opaque(src);
                    if (box.Width <= 0 || box.Height <= 0) return false;
                    int side = Math.Max(box.Width, box.Height);
                    using (var outImg = new System.Drawing.Bitmap(96, 96, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    {
                        using (var g = System.Drawing.Graphics.FromImage(outImg))
                        {
                            g.Clear(System.Drawing.Color.Transparent);
                            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                            float scale = 96f / side;
                            float w = box.Width * scale, h = box.Height * scale;
                            g.DrawImage(src, new System.Drawing.RectangleF((96 - w) / 2, (96 - h) / 2, w, h), box, System.Drawing.GraphicsUnit.Pixel);
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        outImg.Save(target, System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                return true;
            }
            catch { return false; }
        }
        static System.Drawing.Rectangle Opaque(System.Drawing.Bitmap bmp)
        {
            var rect = new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride; var bytes = new byte[stride * bmp.Height];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                int minX = bmp.Width, minY = bmp.Height, maxX = -1, maxY = -1;
                for (int y = 0; y < bmp.Height; y++)
                    for (int x = 0; x < bmp.Width; x++)
                        if (bytes[y * stride + x * 4 + 3] > 16) { if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y; }
                return maxX < 0 ? System.Drawing.Rectangle.Empty : System.Drawing.Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1);
            }
            finally { bmp.UnlockBits(data); }
        }
        internal static byte[] Http(string url)
        {
            try { System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12; } catch { }
            var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
            request.Timeout = 15000; request.ReadWriteTimeout = 15000; request.UserAgent = "RiftSwitch";
            using (var response = request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                stream.CopyTo(ms);
                if (ms.Length > 4 * 1024 * 1024) throw new InvalidDataException("Respuesta demasiado grande.");
                return ms.ToArray();
            }
        }
    }
}

namespace RiftSwitch
{
    /// <summary>
    /// Otras imágenes del cliente de LoL: retratos de campeones, esencia azul, RP y emblemas de honor.
    /// Mismo origen y tratamiento que los emblemas de liga; quedan en %LOCALAPPDATA%\RiftSwitch\icons\art.
    /// </summary>
    internal static class GameArt
    {
        const string Cdn = "https://raw.communitydragon.org/latest/plugins/";
        static readonly object gate = new object();
        static readonly Dictionary<string, System.Drawing.Image> memory = new Dictionary<string, System.Drawing.Image>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static string FileFor(string key) { return Path.Combine(Path.Combine(IconCache.Folder, "art"), key + ".png"); }
        internal static string Champion(int id) { return "champ-" + id; }
        internal static string Honor(int level) { return "honor-" + Math.Max(0, Math.Min(5, level)); }
        internal const string BlueEssence = "be", RiotPoints = "rp";

        internal static System.Drawing.Image Get(string key)
        {
            if (String.IsNullOrEmpty(key)) return null;
            lock (gate)
            {
                System.Drawing.Image img;
                if (memory.TryGetValue(key, out img)) return img;
                string path = FileFor(key);
                if (!File.Exists(path)) return null;
                try
                {
                    using (var ms = new MemoryStream(File.ReadAllBytes(path)))
                    using (var loaded = System.Drawing.Image.FromStream(ms)) img = new System.Drawing.Bitmap(loaded);
                    memory[key] = img; return img;
                }
                catch { try { File.Delete(path); } catch { } return null; }
            }
        }
        internal static bool Has(string key) { return File.Exists(FileFor(key)); }
        /// <summary>Ruta en el cliente de LoL y en CommunityDragon para cada imagen.</summary>
        static bool Sources(string key, out string client, out string cdn)
        {
            client = cdn = null;
            if (key == BlueEssence) { client = "/fe/lol-static-assets/images/be-icon.png"; cdn = Cdn + "rcp-fe-lol-static-assets/global/default/images/be-icon.png"; }
            else if (key == RiotPoints) { client = "/fe/lol-static-assets/images/icon-rp-72.png"; cdn = Cdn + "rcp-fe-lol-static-assets/global/default/images/icon-rp-72.png"; }
            else if (key.StartsWith("honor-"))
            {
                int level; Int32.TryParse(key.Substring(6), out level);
                string file = level >= 1 ? "emblem_level_" + level + ".png" : "emblem_0.png";
                client = "/fe/lol-static-assets/images/honor/profile/" + file; cdn = Cdn + "rcp-fe-lol-static-assets/global/default/images/honor/profile/" + file;
            }
            else if (key.StartsWith("champ-"))
            {
                int id;
                if (!Int32.TryParse(key.Substring(6), out id) || id <= 0) return false;
                client = "/lol-game-data/assets/v1/champion-icons/" + id + ".png"; cdn = Cdn + "rcp-be-lol-game-data/global/default/v1/champion-icons/" + id + ".png";
            }
            else return false;
            return true;
        }
        /// <summary>Baja las imágenes que falten. Devuelve cuántas guardó.</summary>
        internal static int FetchMany(IEnumerable<string> keys, LocalApi lcu)
        {
            int saved = 0;
            foreach (string key in keys.Distinct())
            {
                if (Has(key)) continue;
                lock (gate) { if (failed.Contains(key)) continue; }
                string client, cdn;
                if (!Sources(key, out client, out cdn)) continue;
                byte[] data = lcu == null ? null : lcu.Download(client);
                if (!EmblemCache.SaveTrimmed(FileFor(key), data))
                {
                    try { data = EmblemCache.Http(cdn); } catch (Exception ex) { Log.Write("No se pudo descargar " + key + ": " + ex.Message); data = null; }
                    if (!EmblemCache.SaveTrimmed(FileFor(key), data)) { lock (gate) failed.Add(key); continue; }
                }
                saved++;
            }
            if (saved > 0) Log.Write("Imágenes del juego guardadas: " + saved + ".");
            return saved;
        }
    }
}
