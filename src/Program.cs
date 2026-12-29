using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("AUREX SCALE")]
[assembly: AssemblyProduct("AUREX SCALE")]
[assembly: AssemblyDescription("برنامج الموازين")]
[assembly: AssemblyCompany("IT-OSAMA ZIDAN")]
[assembly: AssemblyCopyright("IT-OSAMA ZIDAN 2026")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace DibalApp
{
    // The pages are served on 127.0.0.1 to this computer only and shown in the program's own window (Window.cs).
    static class Program
    {
        static string dir, token, session, role = "admin"; static int badTries; static DateTime waitUntil; static int port; static DateTime lastPing = DateTime.UtcNow;
        static readonly object gate = new object();
        static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 50000000 };
        static string outFile = ""; static object got; static int[] owners = new int[0]; static ScaleClient running; static int done, total; static bool busy; static string result = "", error = ""; static readonly List<string> log = new List<string>();

        [STAThread]
        static void Main(string[] args)
        {
            dir = Environment.GetEnvironmentVariable("DIBAL_DATA") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DibalScale");
            Directory.CreateDirectory(Path.Combine(dir, "backups"));
            test = args.Length > 0; string lockFile = Path.Combine(dir, "running.txt");
            bool first; Mutex m = new Mutex(true, "DibalScaleApp", out first);
            if (!first)
            {
                try { using (EventWaitHandle w = EventWaitHandle.OpenExisting("AurexScaleShow")) w.Set(); }
                catch { MessageBox.Show("النسخة القديمة لسا مفتوحة. سكّرها واستنى 3 دقايق، وافتح البرنامج من جديد.", "AUREX SCALE"); }
                return;
            }
            try
            {
                token = Guid.NewGuid().ToString("N");
                TcpListener l = new TcpListener(IPAddress.Loopback, 0); l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port;
                string url = "http://127.0.0.1:" + port + "/?t=" + token;
                new Thread(delegate() { while (true) { TcpClient c = l.AcceptTcpClient(); ThreadPool.QueueUserWorkItem(delegate { Serve(c); }); } }) { IsBackground = true }.Start();
                if (test) { File.WriteAllText(lockFile, url); Console.WriteLine(url); KeepAlive(); }
                else if (!MainWindow.Run(url, dir, delegate { return busy; })) { Open(url); KeepAlive(); }
            }
            catch (Exception e) { MessageBox.Show("ما قدر البرنامج يفتح:\n" + e.Message, "AUREX SCALE"); }
            finally { try { File.Delete(lockFile); } catch { } GC.KeepAlive(m); }
        }

        // Without a window of our own the browser window tells us it is still open. A sleeping computer does not count.
        static void KeepAlive()
        {
            DateTime last = DateTime.UtcNow; lastPing = last;
            while (busy || DateTime.UtcNow - lastPing < TimeSpan.FromMinutes(3)) { Thread.Sleep(2000); if (DateTime.UtcNow - last > TimeSpan.FromSeconds(30)) lastPing = DateTime.UtcNow; last = DateTime.UtcNow; }
        }

        static void Open(string url)
        {
            foreach (string root in new[] { Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramW6432") })
                foreach (string b in new[] { @"Microsoft\Edge\Application\msedge.exe", @"Google\Chrome\Application\chrome.exe" })
                {
                    if (string.IsNullOrEmpty(root)) continue; string p = Path.Combine(root, b);
                    if (File.Exists(p)) { Process.Start(p, "--app=\"" + url + "\" --window-size=1280,840"); return; }
                }
            Process.Start(url);
        }

        static void Serve(TcpClient c)
        {
            try
            {
                using (c)
                {
                    c.ReceiveTimeout = 15000; NetworkStream s = c.GetStream(); List<byte> h = new List<byte>(); int b;
                    while ((b = s.ReadByte()) >= 0) { h.Add((byte)b); int n = h.Count; if (n > 3 && h[n - 1] == 10 && h[n - 2] == 13 && h[n - 3] == 10 && h[n - 4] == 13) break; if (n > 32768) return; }
                    string[] lines = Encoding.ASCII.GetString(h.ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.None); string[] q = lines[0].Split(' '); if (q.Length < 2) return;
                    Dictionary<string, string> head = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string x in lines.Skip(1)) { int i = x.IndexOf(':'); if (i > 0) head[x.Substring(0, i)] = x.Substring(i + 1).Trim(); }
                    string v; int len = head.TryGetValue("Content-Length", out v) ? int.Parse(v) : 0; if (len < 0 || len > 40000000) return;
                    byte[] body = new byte[len]; int got = 0; while (got < len) { int n = s.Read(body, got, len - got); if (n <= 0) return; got += n; }
                    string path = q[1].Split('?')[0]; string type = "application/json; charset=utf-8"; int code = 200; byte[] o;
                    if (!head.TryGetValue("Host", out v) || v != "127.0.0.1:" + port) { code = 403; o = new byte[0]; }
                    else if (path.StartsWith("/api/"))
                    {
                        if (!head.TryGetValue("X-Token", out v) || v != token) { code = 403; o = new byte[0]; }
                        else
                        {
                            lastPing = DateTime.UtcNow;
                            try
                            {
                                string a = path.Substring(5), txt = Encoding.UTF8.GetString(body); string sv;
                                if (a == "login") o = Encoding.UTF8.GetBytes(Auth(a, txt));
                                else if (a == "state") o = Encoding.UTF8.GetBytes(json.Serialize(new { first = !Active() }));
                                else if (a == "owner") o = Encoding.UTF8.GetBytes(Owner(txt));
                                else if (a == "setup") o = Encoding.UTF8.GetBytes(Setup(txt));
                                else if (session == null || !head.TryGetValue("X-Session", out sv) || sv != session) { code = 401; o = Encoding.UTF8.GetBytes(json.Serialize(new { error = "لازم تسجّل دخول." })); }
                                else o = Encoding.UTF8.GetBytes(a == "password" && role == "admin" ? Auth(a, txt) : Api(a, txt));
                            }
                            catch (Exception e) { code = 400; o = Encoding.UTF8.GetBytes(json.Serialize(new { error = ScaleClient.Inner(e) })); }
                        }
                    }
                    else
                    {
                        string name = path == "/" ? "index.html" : path.Substring(1);
                        using (Stream r = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                        {
                            if (r == null) { code = 404; o = new byte[0]; } else { MemoryStream ms = new MemoryStream(); r.CopyTo(ms); o = ms.ToArray(); }
                        }
                        type = name.EndsWith(".html") ? "text/html; charset=utf-8" : name.EndsWith(".js") ? "text/javascript; charset=utf-8" : name.EndsWith(".png") ? "image/png" : name.EndsWith(".webp") ? "image/webp" : "font/woff2";
                    }
                    byte[] t = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + " X\r\nContent-Type: " + type + "\r\nContent-Length: " + o.Length + "\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n");
                    s.Write(t, 0, t.Length); s.Write(o, 0, o.Length); s.Flush();
                }
            }
            catch { }
        }

        // Every new computer asks once for the owner's original password. The program holds only a short slow check of it,
        // put in at build time from a file that is not in the repository (tools/owner_key.py).
        static bool OwnerOk(string pw)
        {
            string key; using (Stream k = Assembly.GetExecutingAssembly().GetManifestResourceStream("owner.key"))
            {
                if (k == null) throw new InvalidOperationException("هاي نسخة ناقصة. نزّل البرنامج من صفحته الرسمية.");
                using (StreamReader z = new StreamReader(k)) key = z.ReadToEnd().Trim();
            }
            string[] f = key.Split('|'); StringBuilder t = new StringBuilder();
            foreach (char c in (pw ?? "").Trim()) t.Append(c >= '\u0660' && c <= '\u0669' ? (char)(c - '\u0660' + '0') : c);
            using (Rfc2898DeriveBytes d = new Rfc2898DeriveBytes(t.ToString(), Convert.FromBase64String(f[0]), int.Parse(f[1], CultureInfo.InvariantCulture)))
            { byte[] h = d.GetBytes(4); return ((h[0] << 16 | h[1] << 8 | h[2]) >> 4) == int.Parse(f[2], CultureInfo.InvariantCulture); }
        }
        static void OwnerCheck(string pw)
        {
            if (DateTime.UtcNow < waitUntil) throw new InvalidOperationException("محاولات كتيرة غلط. استنى نص دقيقة وجرّب.");
            if (OwnerOk(pw)) { badTries = 0; return; }
            if (++badTries >= 5) { badTries = 0; waitUntil = DateTime.UtcNow.AddSeconds(30); }
            throw new InvalidOperationException("كلمة المرور الأصلية غلط. البرنامج ما بيفتح على هاد الكمبيوتر بدونها.");
        }
        static string Owner(string body)
        {
            lock (gate)
            {
                if (Active()) throw new InvalidOperationException("البرنامج مفعّل على هاد الكمبيوتر من قبل.");
                OwnerCheck((string)((Dictionary<string, object>)json.DeserializeObject(body))["owner"]); return "{}";
            }
        }
        // The account belongs to this computer: a copied data folder asks for the original password again
        static string Machine()
        {
            object v = null;
            try { using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default)) using (RegistryKey k = b.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography")) if (k != null) v = k.GetValue("MachineGuid"); } catch { }
            return v as string ?? Environment.MachineName;
        }
        static bool Active()
        {
            try
            {
                if (!File.Exists(AuthFile)) return false;
                Dictionary<string, object> f = (Dictionary<string, object>)json.DeserializeObject(File.ReadAllText(AuthFile, Encoding.UTF8)); object pc;
                return f.TryGetValue("pc", out pc) && (string)pc == Hash(Machine(), Convert.FromBase64String((string)f["salt"]));
            }
            catch { return false; }
        }
        // One admin user. The new password is chosen after the original one, and only a salted hash is kept.
        static string AuthFile { get { return Path.Combine(dir, "admin.json"); } }
        static Dictionary<string, object> Account()
        {
            if (Active()) return (Dictionary<string, object>)json.DeserializeObject(File.ReadAllText(AuthFile, Encoding.UTF8));
            throw new InvalidOperationException("هاد الكمبيوتر لسا مش مفعّل. سكّر البرنامج وافتحه من جديد.");
        }
        static string Hash(string pw, byte[] salt) { using (Rfc2898DeriveBytes k = new Rfc2898DeriveBytes(pw, salt, 60000)) return Convert.ToBase64String(k.GetBytes(32)); }
        static void SetPassword(string user, string pw)
        {
            if (user.Length < 3) throw new ArgumentException("اسم المستخدم لازم يكون 3 أحرف على الأقل");
            if (pw.Length < 6) throw new ArgumentException("كلمة السر لازم تكون 6 خانات على الأقل");
            byte[] salt = new byte[16]; using (RandomNumberGenerator g = RandomNumberGenerator.Create()) g.GetBytes(salt);
            File.WriteAllText(AuthFile, json.Serialize(new { user, salt = Convert.ToBase64String(salt), hash = Hash(pw, salt), pc = Hash(Machine(), salt) }), Encoding.UTF8);
        }
        static string NewSession(string r) { session = Guid.NewGuid().ToString("N"); role = r; return json.Serialize(new { session, role }); }
        // Staff accounts: "price" edits items and prices, "send" only sends and reads. Hashes only.
        static string UsersFile { get { return Path.Combine(dir, "users.json"); } }
        static List<Dictionary<string, object>> Users() { return File.Exists(UsersFile) ? ((object[])json.DeserializeObject(File.ReadAllText(UsersFile, Encoding.UTF8))).Cast<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>(); }
        static readonly string[] StaffCalls = { "ping", "load", "save", "progress", "cancel", "log", "sales", "received", "export", "send", "getsales", "check", "plan", "live", "photos" };
        static object Get(object o, string k) { Dictionary<string, object> d = o as Dictionary<string, object>; object v; return d != null && d.TryGetValue(k, out v) ? v : null; }
        // True when b keeps everything in a. New keys are only tolerated where the page fills in defaults.
        static bool Same(object a, object b, int depth, Func<string, int, bool> skip)
        {
            Dictionary<string, object> x = a as Dictionary<string, object>, y = b as Dictionary<string, object>;
            if (x != null)
            {
                if (y == null) return false;
                foreach (string k in x.Keys) { if (skip(k, depth)) continue; object v; if (!y.TryGetValue(k, out v) || !Same(x[k], v, depth + 1, skip)) return false; }
                if (depth > 2) foreach (string k in y.Keys) if (!x.ContainsKey(k)) return false;
                return true;
            }
            object[] m = a as object[], n = b as object[];
            if (m != null) { if (n == null || m.Length != n.Length) return false; for (int i = 0; i < m.Length; i++) if (!Same(m[i], n[i], depth + 1, skip)) return false; return true; }
            return y == null && n == null && json.Serialize(a) == json.Serialize(b);
        }
        static void StaffSave(string now, string next)
        {
            bool price = role == "price";
            Func<string, int, bool> skip = delegate(string k, int d) { return d == 0 ? k == "rev" || k == "cur" || k == "au" || k == "auMsg" || price && k == "plans" : d == 2 && (k == "sent" || price && (k == "items" || k == "imported")); };
            if (!Same(json.DeserializeObject(now), json.DeserializeObject(next), 0, skip)) throw new InvalidOperationException("هاد التغيير للمدير بس. ما انحفظ إشي.");
        }
        static string Txt(object o, string k) { return Convert.ToString(Get(o, k)) ?? ""; }
        static int Int(object o, string k) { object v = Get(o, k); return v == null || "".Equals(v) ? 0 : Convert.ToInt32(v); }
        // Everything an employee sends must be what is saved, not only the price
        static bool AsSaved(object i, object h, object s)
        {
            object x = Get(h, "x");
            foreach (string k in new string[] { "name", "more" }) if (Txt(i, k) != Txt(h, k)) return false;
            foreach (string k in new string[] { "price", "key", "cost" }) if (Int(i, k) != Int(h, k)) return false;
            if (true.Equals(Get(i, "unit")) != true.Equals(Get(h, "unit")) || Txt(i, "raw") != Txt(h, "h3") || Int(i, "off") != Int(x, "off")) return false;
            // -1 leaves the field as it is on the scale, 0 clears it: both only where nothing is saved
            foreach (string k in new string[] { "lab", "exp", "pack", "tare", "oid", "vat" }) { int v = Int(i, k); if (Get(x, k) == null ? v != 0 && v != -1 : v != Int(x, k)) return false; }
            int sec = Int(i, "section"); if (Int(x, "sec") > 0 ? sec != Int(x, "sec") : sec != 0 && sec != Int(s, "sec")) return false;
            object[] t = Get(i, "texts") as object[], w = Get(x, "tx") as object[] ?? new object[0];
            if (t != null) for (int n = 0; n < Math.Max(t.Length, w.Length); n++) if ((n < t.Length ? Convert.ToString(t[n]) : "") != (n < w.Length ? Convert.ToString(w[n]) : "")) return false;
            return true;
        }
        static void StaffSend(Dictionary<string, object> p)
        {
            if (Get(p, "setup") != null) throw new InvalidOperationException("إعدادات الميزان للمدير بس.");
            object s = ((object[])Get(json.DeserializeObject(Load()), "scales")).FirstOrDefault(z => (string)Get(z, "ip") == (string)Get(p, "ip"));
            if (s == null || true.Equals(Get(s, "lock"))) throw new InvalidOperationException("هاد الميزان مقفول.");
            object[] have = (object[])Get(s, "items");
            bool ok = Txt(p, "master") == Txt(s, "master") && Txt(p, "grp") == Txt(s, "grp") && true.Equals(Get(p, "wide")) == true.Equals(Get(s, "long"));
            foreach (object i in (object[])Get(p, "items")) { object h = have.FirstOrDefault(z => Convert.ToInt32(Get(z, "code")) == Convert.ToInt32(Get(i, "code"))); if (!ok || Txt(i, "op") == "B" || h == null || !AsSaved(i, h, s)) throw new InvalidOperationException("الصنف مش زي المحفوظ. ما انبعت إشي."); }
        }
        static string UserAdmin(string a, Dictionary<string, object> p)
        {
            List<Dictionary<string, object>> L = Users();
            if (a == "users") return json.Serialize(L.Select(z => new { user = z["user"], role = z["role"] }).ToArray());
            string u = ((string)p["user"]).Trim();
            if (a == "useradd")
            {
                string pw = (string)p["password"], r = (string)p["role"];
                if (u.Length < 3 || u.Length > 20) throw new ArgumentException("اسم الموظف من 3 لـ 20 حرف"); if (pw.Length < 6) throw new ArgumentException("كلمة السر لازم تكون 6 خانات على الأقل"); if (r != "price" && r != "send") throw new ArgumentException("role");
                if (string.Equals(u, (string)Account()["user"], StringComparison.OrdinalIgnoreCase) || L.Any(z => string.Equals(u, (string)z["user"], StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("هاد الاسم موجود. اختار اسم تاني.");
                byte[] salt = new byte[16]; using (RandomNumberGenerator g = RandomNumberGenerator.Create()) g.GetBytes(salt);
                L.Add(new Dictionary<string, object> { { "user", u }, { "role", r }, { "salt", Convert.ToBase64String(salt) }, { "hash", Hash(pw, salt) } });
            }
            else L.RemoveAll(z => (string)z["user"] == u);
            File.WriteAllText(UsersFile, json.Serialize(L), Encoding.UTF8); return "{}";
        }
        // Price changes that are due. Done here so that they also work when a cashier is signed in.
        static string Plan(Dictionary<string, object> p)
        {
            Dictionary<string, object> d = (Dictionary<string, object>)json.DeserializeObject(Load()); int rev = Convert.ToInt32(d["rev"]);
            if (rev != Convert.ToInt32(p["rev"])) throw new InvalidOperationException("البيانات تغيّرت من نافذة تانية. سكّر هاي النافذة وافتح البرنامج من جديد.");
            string now = DateTime.Now.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture); List<object> o = new List<object>(), ids = new List<object>(); int skip = 0;
            foreach (Dictionary<string, object> q in ((object[])(Get(d, "plans") ?? new object[0])).Cast<Dictionary<string, object>>().Where(z => Get(z, "done") == null && string.CompareOrdinal((string)z["at"], now) <= 0).OrderBy(z => (string)z["at"], StringComparer.Ordinal))
            {
                foreach (Dictionary<string, object> c in ((object[])q["items"]).Cast<Dictionary<string, object>>())
                {
                    object s = ((object[])d["scales"]).FirstOrDefault(z => (string)Get(z, "id") == (string)c["id"]); int price = Convert.ToInt32(c["price"]);
                    Dictionary<string, object> i = s == null ? null : (Dictionary<string, object>)((object[])Get(s, "items")).FirstOrDefault(z => Convert.ToInt32(Get(z, "code")) == Convert.ToInt32(c["code"]));
                    if (i == null || price < 1 || price > 999999 || Convert.ToInt32(Get(Get(i, "x"), "off") ?? 0) >= price) { skip++; continue; }
                    i["price"] = price; o.Add(new { id = c["id"], code = c["code"], price });
                }
                q["done"] = 1; ids.Add(q["id"]);
            }
            if (ids.Count > 0) { d["rev"] = ++rev; Backup("قبل أسعار بموعد"); Store(json.Serialize(d)); }
            return json.Serialize(new { rev, items = o, ids, skip });
        }
        static void Store(string d) { string tmp = DataFile + ".tmp"; File.WriteAllText(tmp, d, Encoding.UTF8); if (File.Exists(DataFile)) File.Replace(tmp, DataFile, null); else File.Move(tmp, DataFile); }
        // Runs once on a new computer: the original password first, then the owner chooses the admin password.
        static string Setup(string body)
        {
            lock (gate)
            {
                if (Active()) throw new InvalidOperationException("كلمة سر المدير موجودة من قبل.");
                Dictionary<string, object> p = (Dictionary<string, object>)json.DeserializeObject(body);
                OwnerCheck((string)p["owner"]);
                if (OwnerOk((string)p["password"])) throw new ArgumentException("اختار كلمة جديدة غير الأصلية");
                SetPassword("admin", (string)p["password"]); return NewSession("admin");
            }
        }
        static string Auth(string a, string body)
        {
            lock (gate)
            {
                Dictionary<string, object> p = (Dictionary<string, object>)json.DeserializeObject(body);
                string user = ((string)p["user"]).Trim(), pw = (string)p["password"];
                if (DateTime.UtcNow < waitUntil) throw new InvalidOperationException("محاولات كتيرة غلط. استنى نص دقيقة وجرّب.");
                Dictionary<string, object> f = Account(); string r = "admin";
                if (a == "login") { Dictionary<string, object> e = Users().FirstOrDefault(z => string.Equals(user, (string)z["user"], StringComparison.OrdinalIgnoreCase)); if (e != null) { f = e; r = (string)e["role"]; } }
                string h = Hash(pw, Convert.FromBase64String((string)f["salt"])), want = (string)f["hash"]; int diff = h.Length ^ want.Length;
                for (int i = 0; i < h.Length && i < want.Length; i++) diff |= h[i] ^ want[i];
                if (diff != 0 || !string.Equals(user, (string)f["user"], StringComparison.OrdinalIgnoreCase))
                {
                    if (++badTries >= 5) { badTries = 0; waitUntil = DateTime.UtcNow.AddSeconds(30); }
                    throw new InvalidOperationException("اسم المستخدم أو كلمة السر غلط.");
                }
                badTries = 0;
                if (a == "password") { SetPassword(user, (string)p["next"]); return "{}"; }
                return NewSession(r);
            }
        }

        // The owner's own pictures of his scales. They stay in the data folder on this computer: "s-" one scale, "m-" every scale of a model.
        static string PhotoDir { get { return Path.Combine(dir, "photos"); } }
        static string Photos()
        {
            Dictionary<string, string> r = new Dictionary<string, string>();
            if (Directory.Exists(PhotoDir)) foreach (string f in Directory.GetFiles(PhotoDir, "*.jpg").Take(200)) r[Path.GetFileNameWithoutExtension(f)] = "data:image/jpeg;base64," + Convert.ToBase64String(File.ReadAllBytes(f));
            return json.Serialize(r);
        }
        static string Photo(string name, string data)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"\A(s-[a-z0-9]{1,20}|m-[A-Za-z0-9 -]{1,30})\z")) throw new ArgumentException("name");
            string f = Path.Combine(PhotoDir, name + ".jpg"); if (string.IsNullOrEmpty(data)) { if (File.Exists(f)) File.Delete(f); return "{}"; }
            byte[] b; try { b = Convert.FromBase64String(data); } catch (FormatException) { b = new byte[0]; }
            if (b.Length < 4 || b.Length > 3000000 || b[0] != 0xFF || b[1] != 0xD8 || b[2] != 0xFF) throw new ArgumentException("الملف مش صورة.");
            Directory.CreateDirectory(PhotoDir); File.WriteAllBytes(f, b); return "{}";
        }

        static bool test;
        static string SalesDir { get { return Path.Combine(dir, "sales"); } }
        static string Home { get { return Environment.GetEnvironmentVariable("DIBAL_DATA") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AUREX SCALE"); } }
        static string DataFile { get { return Path.Combine(dir, "items.json"); } }
        static string Load() { return File.Exists(DataFile) ? File.ReadAllText(DataFile, Encoding.UTF8) : "null"; }
        static int Rev(string s) { if (s.Trim() == "null") return 0; Dictionary<string, object> d = json.DeserializeObject(s) as Dictionary<string, object>; return d == null ? 0 : Convert.ToInt32(d["rev"]); }
        static void Backup(string why)
        {
            if (!File.Exists(DataFile)) return;
            File.Copy(DataFile, Path.Combine(dir, "backups", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "_" + why + ".json"), true);
            foreach (string f in Directory.GetFiles(Path.Combine(dir, "backups"), "*.json").OrderByDescending(x => x).Skip(60)) File.Delete(f);
        }

        // Network state of each scale at its own address. 2 = the scale port answers, 1 = something answers but not on that port, 0 = nothing.
        // A ping is enough while the scale is known; its port is opened only for the first check or when the user asks.
        static string Net(Dictionary<string, object> p)
        {
            string txt; lock (gate) { if (busy) return "{}"; txt = Load(); } if (txt == "null") return "{}";
            object[] ips = (object[])Get(p, "ips"); HashSet<string> deep = new HashSet<string>(((object[])Get(p, "deep")).Cast<string>());
            HashSet<string> ok = new HashSet<string>(((object[])Get(json.DeserializeObject(txt), "scales")).Where(z => !true.Equals(Get(z, "lock"))).Select(z => (string)Get(z, "ip")));
            Dictionary<string, int> r = new Dictionary<string, int>(); List<Thread> all = new List<Thread>();
            foreach (string s in ips.Cast<string>().Distinct().Where(z => ok.Contains(z)))
            {
                string ip = s; IPAddress x; if (!IPAddress.TryParse(ip, out x)) continue;
                Thread t = new Thread(delegate()
                {
                    bool ping = false; int v;
                    try { using (System.Net.NetworkInformation.Ping g = new System.Net.NetworkInformation.Ping()) for (int i = 0; i < 2 && !ping; i++) ping = g.Send(x, 1000).Status == System.Net.NetworkInformation.IPStatus.Success; } catch { }
                    if (ping && !deep.Contains(ip)) v = 2; else v = PortOpen(x) ? 2 : ping ? 1 : 0;
                    lock (r) r[ip] = v;
                }) { IsBackground = true }; all.Add(t); t.Start();
            }
            foreach (Thread t in all) t.Join(6000);
            lock (r) return json.Serialize(r);
        }
        static bool PortOpen(IPAddress x)
        {
            using (Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
                try { IAsyncResult w = s.BeginConnect(x, 3000, null, null); if (!w.AsyncWaitHandle.WaitOne(1500)) return false; s.EndConnect(w); return true; } catch { return false; }
        }

        static string Api(string a, string body)
        {
            Dictionary<string, object> p = string.IsNullOrEmpty(body) ? new Dictionary<string, object>() : (Dictionary<string, object>)json.DeserializeObject(body);
            if (role != "admin" && !StaffCalls.Contains(a)) throw new InvalidOperationException("هاد الإشي للمدير بس.");
            if (a == "ping") return "{}";
            if (a == "live") return Net(p);
            if (a == "users" || a == "useradd" || a == "userdel") lock (gate) return UserAdmin(a, p);
            if (a == "plan") lock (gate) return Plan(p);
            if (a == "send" && role != "admin") StaffSend(p);
            if (a == "photos") return Photos();
            if (a == "photo") return Photo((string)p["name"], (string)p["data"]);
            if (a == "load") lock (gate) return Load();
            if (a == "save") lock (gate)
            {
                string d = (string)p["data"]; if (Rev(d) != Rev(Load()) + 1) throw new InvalidOperationException("البيانات تغيّرت من نافذة تانية. سكّر هاي النافذة وافتح البرنامج من جديد.");
                if (role != "admin") StaffSave(Load(), d); if (p.ContainsKey("why")) Backup((string)p["why"]);
                Store(d);
                return "{}";
            }
            if (a == "backups") lock (gate) return json.Serialize(Directory.GetFiles(Path.Combine(dir, "backups"), "*.json").OrderByDescending(x => x).Take(12).Select(f => Path.GetFileNameWithoutExtension(f)).ToArray());
            if (a == "backup") { string n = Path.GetFileName((string)p["name"]); return File.ReadAllText(Path.Combine(dir, "backups", n + ".json"), Encoding.UTF8); }
            if (a == "progress") lock (log) return json.Serialize(new { busy, done, total, result, error, file = outFile, item = done > 0 && done <= owners.Length ? owners[done - 1] : -1, log = log.ToArray() });
            if (a == "received") return json.Serialize(got);
            if (a == "cancel") { ScaleClient r = running; if (r != null) r.Cancel = true; return "{}"; }
            if (a == "net") return json.Serialize(System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up).SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(u.Address)).Select(u => u.Address.ToString()).Distinct().ToArray());
            if (a == "log") { string f = Path.Combine(dir, "log.txt"); if (!File.Exists(f)) return "[]"; string[] q = File.ReadAllLines(f, Encoding.UTF8); return json.Serialize(q.Skip(Math.Max(0, q.Length - 300)).Reverse().ToArray()); }
            if (a == "sales")
            {
                string from = (string)p["from"], to = (string)p["to"]; List<object> o = new List<object>(); int other = 0;
                lock (gate) if (Directory.Exists(SalesDir)) foreach (string f in Directory.GetFiles(SalesDir, "*.txt")) foreach (string x in File.ReadAllLines(f, Records.Arabic).Distinct())
                {
                    List<Records.Sale> q = Records.Sales(x); if (q.Count == 0) { other++; continue; }
                    foreach (Records.Sale v in q) if (string.CompareOrdinal(v.Date.Substring(0, 10), from) >= 0 && string.CompareOrdinal(v.Date.Substring(0, 10), to) <= 0) o.Add(new { ip = Path.GetFileNameWithoutExtension(f), t = v.Ticket, d = v.Date, s = v.Seller, c = v.Code, a = v.Return ? -v.Amount : v.Amount, q = v.Return ? -v.Qty : v.Qty, p = v.Price, u = v.Unit, x = v.Void });
                }
                return json.Serialize(new { lines = o, other });
            }
            if (a == "files")
            {
                string k = (string)p["kind"]; if (k != "designs" && k != "full") throw new ArgumentException("kind");
                return json.Serialize(Directory.Exists(Home) ? Directory.GetFiles(Home, k + "_*.txt").OrderByDescending(File.GetLastWriteTime).Take(30).Select(f => new { name = Path.GetFileName(f), records = new FileInfo(f).Length / 130 }).ToArray() : new object[0]);
            }
            if (a == "export")
            {
                string n = Path.GetFileName((string)p["name"]); if (!n.EndsWith(".xlsx") || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new ArgumentException("اسم الملف مش صحيح");
                Directory.CreateDirectory(Home); string f = Path.Combine(Home, n);
                try { File.WriteAllBytes(f, Convert.FromBase64String((string)p["data"])); } catch (IOException) { throw new InvalidOperationException("الملف مفتوح بإكسل. سكّره وجرّب مرة تانية."); }
                if (!test) try { Process.Start(f); } catch { }
                return json.Serialize(new { file = f });
            }
            if (a == "check" || a == "send" || a == "receive" || a == "sendfile" || a == "getsales")
            {
                ScaleClient c = new ScaleClient { Ip = (string)p["ip"], PcIp = (string)p["pc"], Master = (string)p["master"], Log = delegate(string s) { lock (log) log.Add(s); }, Sent = delegate(int n) { done = n; } };
                IPAddress x; int mn; if (!IPAddress.TryParse(c.Ip, out x)) throw new ArgumentException("عنوان IP الميزان مش صحيح");
                { object g; if (p.TryGetValue("grp", out g) && g != null) { if (!System.Text.RegularExpressions.Regex.IsMatch((string)g, "^[0-9]{2}$")) throw new ArgumentException("رقم المجموعة لازم يكون رقمين، زي 50"); c.Group = (string)g; } }
                if (c.Master.Length != 2 || !int.TryParse(c.Master, NumberStyles.None, CultureInfo.InvariantCulture, out mn)) throw new ArgumentException("رقم الميزان لازم يكون رقمين، زي 09");
                foreach (string n in new[] { "DFS", "SchedulerComs", "LBS", "RGI", "RMS", "DLD", "DibalScaleTest" }) if (Process.GetProcessesByName(n).Length > 0) throw new InvalidOperationException("برنامج " + n + " مفتوح. سكّره وجرّب مرة تانية.");
                string what = p.ContainsKey("what") ? (string)p["what"] : "items"; if (what != "items" && what != "designs" && what != "full") throw new ArgumentException("what"); bool full = what == "full";
                if (a == "receive" || a == "getsales") { int tp; if (!int.TryParse(Convert.ToString(p["tx"]), out tp) || tp < 1 || tp > 65535) throw new ArgumentException("منفذ الاستقبال مش صحيح"); c.TxPort = tp; }
                byte[][] recs = null;
                List<int> owner = new List<int>();
                if (a == "send")
                {
                    List<byte[]> o = new List<byte[]>(); object sv;
                    if (p.TryGetValue("setup", out sv) && sv != null)
                    {
                        Dictionary<string, object> u = (Dictionary<string, object>)sv; int sec = Convert.ToInt32(u["section"]);
                        if (u.ContainsKey("barcode") || u.ContainsKey("secName")) if (sec < 1 || sec > 99) throw new ArgumentException("رقم القسم لازم يكون بين 1 و 99");
                        // the other sections go first, so that the main one is the last the scale hears about
                        if (u.ContainsKey("secs")) foreach (Dictionary<string, object> z in ((object[])u["secs"]).Cast<Dictionary<string, object>>()) { int id = Convert.ToInt32(z["id"]); if (id < 1 || id > 99) throw new ArgumentException("رقم القسم لازم يكون بين 1 و 99"); o.AddRange(Records.Section(c.Master, c.Group, id, (string)z["name"])); }
                        if (u.ContainsKey("secName")) o.AddRange(Records.Section(c.Master, c.Group, sec, (string)u["secName"]));
                        if (u.ContainsKey("barcode")) o.AddRange(Records.BarcodeSet(c.Master, c.Group, (string)u["barcode"]));
                        if (u.ContainsKey("cfg")) o.Add(Records.Options(c.Master, c.Group, (string)u["cfg"]));
                        if (u.ContainsKey("cur2")) { Dictionary<string, object> q = (Dictionary<string, object>)u["cur2"]; int rt = Convert.ToInt32(q["rate"]); if (rt < 0 || rt > 999999) throw new ArgumentException("سعر الصرف مش صحيح"); o.Add(Records.Currency(c.Master, c.Group, (string)q["sym"], rt)); }
                        if (u.ContainsKey("vat")) o.Add(Records.Vat(c.Master, c.Group, ((object[])u["vat"]).Select(z => Convert.ToInt32(z)).ToArray()));
                        if (u.ContainsKey("offers")) o.AddRange(Records.Offers(c.Master, c.Group, ((object[])u["offers"]).Cast<Dictionary<string, object>>().Select(z => new Records.Offer { Id = Convert.ToInt32(z["id"]), From = DateTime.ParseExact((string)z["a"], "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture), To = DateTime.ParseExact((string)z["b"], "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture), Days = ((object[])z["d"]).Select(q => (bool)q).ToArray() }).ToList()));
                        if (u.ContainsKey("heads")) o.AddRange(Records.Heads(c.Master, c.Group, ((object[])u["heads"]).Cast<string>().ToArray()));
                        if (u.ContainsKey("gone")) foreach (object z in (object[])u["gone"]) o.AddRange(Records.Client(c.Master, c.Group, Convert.ToInt32(z), false, "", "", "", "", ""));
                        if (u.ContainsKey("clients")) foreach (Dictionary<string, object> z in ((object[])u["clients"]).Cast<Dictionary<string, object>>()) o.AddRange(Records.Client(c.Master, c.Group, Convert.ToInt32(z["code"]), true, (string)z["name"], (string)z["full"], (string)z["addr"], (string)z["city"], (string)z["tax"]));
                        if (u.ContainsKey("pw")) { Dictionary<string, object> z = (Dictionary<string, object>)u["pw"]; o.Add(Records.Password(c.Master, c.Group, Convert.ToInt32(z["type"]), (string)z["old"], (string)z["next"])); }
                        if (u.ContainsKey("ads")) { object[] ad = (object[])u["ads"]; for (int k = 0; k < 4 && k < ad.Length; k++) o.Add(Records.Advert(c.Master, c.Group, k + 1, (string)ad[k])); }
                        if (u.ContainsKey("tares")) o.Add(Records.Tares(c.Master, c.Group, ((object[])u["tares"]).Select(z => Convert.ToInt32(z)).ToArray()));
                        if (u.ContainsKey("sellers")) o.AddRange(Records.Sellers(c.Master, c.Group, ((object[])u["sellers"]).Cast<Dictionary<string, object>>().Select(z => new Records.Seller { Code = Convert.ToInt32(z["code"]), Key = Convert.ToInt32(z["key"]), Name = (string)z["name"] }).ToList()));
                    }
                    while (owner.Count < o.Count) owner.Add(-1);
                    int at = 0;
                    foreach (Dictionary<string, object> i in ((object[])p["items"]).Cast<Dictionary<string, object>>())
                    {
                        object wq; bool wide = p.TryGetValue("wide", out wq) && true.Equals(wq); string op = (string)i["op"]; int code = Convert.ToInt32(i["code"]);
                        if (op == "B") o.Add(Records.Delete(c.Master, c.Group, code, wide));
                        else
                        {
                            Item t = new Item { Op = op == "A" ? "A" : "M", Code = code, Key = Convert.ToInt32(i["key"]), Name = ((string)i["name"]).Trim(), Price = Convert.ToInt32(i["price"]) / 100m, Unit = (bool)i["unit"], Section = Convert.ToInt32(i["section"]), Set = (bool)i["set"], Raw = (string)i["raw"], Label = Convert.ToInt32(i["lab"]), Expiry = Convert.ToInt32(i["exp"]), Packed = Convert.ToInt32(i["pack"]), Tare = Convert.ToInt32(i["tare"]), Offer = Convert.ToInt32(i["off"]), OfferId = Convert.ToInt32(i["oid"]), Vat = Convert.ToInt32(i["vat"]), Cost = Convert.ToInt32(i["cost"]), More = i.ContainsKey("more") ? (string)i["more"] ?? "" : "" };
                            if (t.Offer < 0 || t.Offer > 999999 || t.OfferId > 99 || t.Vat > 99 || t.Cost < 0 || t.Cost > 99999999 || t.Label > 99 || t.Expiry > 999999 || t.Packed > 999999 || t.Tare > 99999) throw new ArgumentException("في رقم كبير زيادة بخيارات ملصق " + t.Name);
                            o.Add(Records.ItemMain(c.Master, c.Group, t, wide));
                            if (t.Set) o.Add(NewItem.Settings(c.Master, c.Group, t));
                            if (t.Op == "A") o.Add(Records.Margins(c.Master, c.Group, code));
                            if (i["texts"] != null) o.AddRange(Records.ItemTexts(c.Master, c.Group, code, ((object[])i["texts"]).Cast<string>().ToArray()));
                        }
                        while (owner.Count < o.Count) owner.Add(at);
                        at++;
                    }
                    if (o.Count == 0) throw new InvalidOperationException("ما في إشي ينبعت.");
                    recs = o.ToArray();
                }
                if (a == "sendfile")
                {
                    string f = Path.Combine(Home, Path.GetFileName((string)p["name"])); byte[] d = File.ReadAllBytes(f); List<byte[]> o = new List<byte[]>();
                    if (d.Length == 0 || d.Length % 130 != 0) throw new InvalidOperationException("الملف ناقص أو خربان.");
                    bool whole = Path.GetFileName(f).StartsWith("full_");
                    if (whole && !Path.GetFileName(f).StartsWith("full_" + c.Ip + "_")) throw new InvalidOperationException("النسخة الكاملة بترجع بس لنفس الميزان اللي انسحبت منه.");
                    byte[] m = Encoding.ASCII.GetBytes(c.Master);
                    if (whole) { byte[] h = new byte[130]; for (int k = 0; k < 130; k++) h[k] = 32; byte[] t = Encoding.ASCII.GetBytes(c.Master + "KB000201"); Buffer.BlockCopy(t, 0, h, 0, t.Length); o.Add(h); }
                    for (int k = 0; k < d.Length; k += 130) { byte[] h = new byte[130]; h[0] = m[0]; h[1] = m[1]; Buffer.BlockCopy(d, k, h, 2, 128); o.Add(h); }
                    recs = o.ToArray(); foreach (byte[] h in recs) owner.Add(-1);
                }
                lock (gate) { if (busy) throw new InvalidOperationException("في إرسال شغال هلأ. استنى يخلص."); busy = true; }
                lock (log) log.Clear(); done = 0; total = recs == null ? 0 : recs.Length; result = error = outFile = ""; got = null; owners = owner.ToArray(); running = c;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        if (a == "getsales")
                        {
                            Directory.CreateDirectory(SalesDir); string f = Path.Combine(SalesDir, c.Ip + ".txt");
                            c.Keep = delegate(byte[] r) { lock (gate) File.AppendAllText(f, Records.Arabic.GetString(r) + "\r\n", Records.Arabic); };
                            int n = c.Sales().Count; got = new { count = n, complete = c.Complete }; result = "ok";
                        }
                        else if (a == "receive")
                        {
                            List<byte[]> raw = c.Receive(what); List<string> bad = new List<string>();
                            string home = Home; Directory.CreateDirectory(home);
                            string file = Path.Combine(home, what + "_" + c.Ip + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".txt");
                            using (FileStream f = File.Create(file)) foreach (byte[] r in raw) { f.Write(r, 2, 128); f.WriteByte(13); f.WriteByte(10); }
                            outFile = file;
                            if (what == "designs" && raw.Count == 0) { File.Delete(file); throw new InvalidOperationException("ما في تصاميم خاصة على هاد الميزان. الميزان شغال على الفورمات الجاهزة."); }
                            if (what == "full") { byte[] z = raw.LastOrDefault(r => r[2] == 'Z' && r[3] == 'H'); got = new { zh = z == null ? null : Records.Arabic.GetString(z, 16, 114) }; }
                            if (what == "items")
                            {
                                List<Item> list = Records.Read(raw, bad);
                                if (list.Count == 0 && raw.Count > 0) throw new InvalidOperationException("الميزان بعت " + raw.Count + " سجل، بس شكلهم مش معروف للبرنامج. ما تغيّر إشي. ابعت هاد الملف: " + file);
                                got = new { complete = c.Complete, bad, items = list.Select(i => new { code = i.Code, name = i.Name, key = i.Key, price = (int)(i.Price * 100), unit = i.Unit, section = i.Section, raw = i.Raw, lab = i.Label, exp = i.Expiry, pack = i.Packed, tare = i.Tare, off = i.Offer, oid = i.OfferId, vat = i.Vat, cost = i.Cost, texts = i.Texts, more = i.More == "" ? null : i.More }).ToArray() };
                            }
                            result = "ok";
                        }
                        else if (recs == null) { if (c.TestConnection()) result = "ok"; else error = "الميزان مش جاهز للاتصال."; }
                        else { c.Send(recs); result = "ok"; }
                    }
                    catch (Exception e) { error = ScaleClient.Inner(e); }
                    finally { running = null; busy = false; }
                    try { lock (log) File.AppendAllText(Path.Combine(dir, "log.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ", CultureInfo.InvariantCulture) + c.Ip + " " + a + " " + done + "/" + total + " " + result + error + " | " + string.Join(" | ", log.ToArray()) + "\r\n", Encoding.UTF8); } catch { }
                });
                return "{}";
            }
            throw new InvalidOperationException("Unknown request");
        }
    }
}
