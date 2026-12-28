using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace DibalApp
{
    public class Item
    {
        public int Code; public int Key; /* 0 = no key */ public string Name; public decimal Price; public bool Unit; public int Section; 
        // Label settings. -1 keeps what is already in Raw (the settings record this item had on the scale).
        public string Op = "M"; public bool Set; public int Label = -1, Expiry = -1, Packed = -1, Tare = -1, Offer, OfferId = -1, Vat = -1, Cost; public string Raw; public string[] Texts;
        // second name lines a scale already had, exactly as they were (kept, because the page shows only the first line)
        public string More = "";
    }

    // One record = exactly 130 bytes, sent as plain TCP.
    public static class Records
    {
        public const int Size = 130;
        public static readonly Encoding Arabic = Encoding.GetEncoding(1256);

        static byte[] New(string head, string group)
        {
            byte[] r = new byte[Size];
            for (int i = 0; i < Size; i++) r[i] = (byte)'0';
            Put(r, 0, head); Put(r, 4, group);
            return r;
        }
        static void Put(byte[] r, int at, string s) { byte[] b = Encoding.ASCII.GetBytes(s); Buffer.BlockCopy(b, 0, r, at, b.Length); }
        static void Spaces(byte[] r, int at, int n) { for (int i = 0; i < n; i++) r[at + i] = (byte)' '; }
        static void Text(byte[] r, int at, int n, string s)
        {
            Spaces(r, at, n);
            byte[] b = Arabic.GetBytes((s ?? "").Replace('\r', ' ').Replace('\n', ' '));
            Buffer.BlockCopy(b, 0, r, at, Math.Min(n, b.Length));
        }

        static int Num(byte[] r, int at, int n)
        {
            int v; string t = Encoding.ASCII.GetString(r, at, n).Trim();
            return int.TryParse(t, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : -1;
        }
        // items out of the records a scale sends back: H2 holds name, key and price, H3 the type and the section
        public static List<Item> Read(List<byte[]> records, List<string> bad)
        {
            Dictionary<int, Item> all = new Dictionary<int, Item>(); List<Item> list = new List<Item>();
            foreach (byte[] r in records)
            {
                if ((r[2] != 'H' && r[2] != 'L') || r[3] != '2' || r[6] == 'B') continue;
                // L2: three name lines of 24, price at 88. H2: two name lines of 30, price at 76. Both exactly as DFS builds them.
                bool h = r[2] == 'H'; int wide = h ? 30 : 24, at0 = h ? 76 : 88;
                string name = Arabic.GetString(r, 16, wide).Replace('\0', ' ').Trim(), more = Arabic.GetString(r, 16 + wide, at0 - 16 - wide).Replace('\0', ' ').TrimEnd();
                if (!h && more != "") { string[] q = Lines(name + " " + more.Trim()); if (q[0] == name && q[1] == more && name.Length + 1 + more.Length <= 30) { name += " " + more; more = ""; } }
                int code = Num(r, 7, 6), key = Num(r, 13, 3), price = Num(r, at0, 8);
                if (code < 1 || name == "" || price < 0) { bad.Add((name == "" ? "صنف بدون اسم" : name) + ": سجل مش مقروء"); continue; }
                Item a = new Item { Code = code, Key = Math.Max(key, 0), Name = name, Price = price / 100m, Offer = Math.Max(Num(r, at0 + 8, 8), 0), Cost = Math.Max(Num(r, at0 + 16, 8), 0), More = more };
                if (all.ContainsKey(code)) list.Remove(all[code]);
                all[code] = a; list.Add(a);
            }
            foreach (byte[] r in records)
            {
                Item a; if ((r[2] != 'H' && r[2] != 'L') || r[3] != '3' || !all.TryGetValue(Num(r, 6, 6), out a)) continue;
                int b = r[2] == 'H' ? 0 : 1; // every field of L3 sits one place earlier than in H3
                a.Unit = r[12] == '1'; a.Section = Math.Max(Num(r, 47 - b, 2), 0); a.Vat = Num(r, 49 - b, 2);
                if (b == 0) { a.Raw = Arabic.GetString(r, 2, 128); a.OfferId = Num(r, 90, 2); } a.Label = Num(r, 39 - b, 2); a.Expiry = Num(r, 14 - b, 6); a.Packed = Num(r, 26 - b, 6); a.Tare = Num(r, 32 - b, 5);
            }
            Dictionary<int, SortedDictionary<int, string>> tx = new Dictionary<int, SortedDictionary<int, string>>();
            foreach (byte[] r in records)
            {
                int code = Num(r, 6, 6); if ((r[2] != 'H' && r[2] != 'L') || r[3] != '4' || !all.ContainsKey(code)) continue;
                if (!tx.ContainsKey(code)) tx[code] = new SortedDictionary<int, string>();
                for (int k = 0; k < 4; k++) { int at = Num(r, 15 + k * 26, 2); if (at >= 0 && at < 20) tx[code][at] = Arabic.GetString(r, 17 + k * 26, 24).Replace('\0', ' ').TrimEnd(); }
            }
            foreach (KeyValuePair<int, SortedDictionary<int, string>> e in tx)
            {
                int n = 0; foreach (KeyValuePair<int, string> l in e.Value) if (l.Value != "") n = l.Key + 1;
                string[] t = new string[n]; for (int i = 0; i < n; i++) if (!e.Value.TryGetValue(i, out t[i])) t[i] = "";
                if (n > 0) all[e.Key].Texts = t;
            }
            return list;
        }

        // a name longer than one 24-character line goes on in the second line, cut between words
        static string[] Lines(string n)
        {
            if (n.Length <= 24) return new string[] { n, "" };
            int k = n.LastIndexOf(' ', 24); if (k < 1) k = 24;
            return new string[] { n.Substring(0, k).TrimEnd(), n.Substring(k).Trim() };
        }

        public static void Check(Item a)
        {
            if (a.Code < 1 || a.Code > 999999) throw new ArgumentException("رقم الصنف لازم يكون بين 1 و 999999");
            if (a.Key < 0 || a.Key > 999) throw new ArgumentException("رقم الزر لازم يكون بين 1 و 999: " + a.Name);
            if (string.IsNullOrWhiteSpace(a.Name)) throw new ArgumentException("اكتب اسم الصنف");
            if (Arabic.GetByteCount(a.Name) > 30) throw new ArgumentException("اسم الصنف أطول من 30 حرف");
            if (a.Price <= 0 || a.Price > 9999.99m) throw new ArgumentException("السعر لازم يكون أكبر من صفر");
        }

        static byte[] Blank(string master, string type, string group) { byte[] r = New(master + type, group); Spaces(r, 6, Size - 6); return r; }

        public static byte[] Delete(string master, string group, int code, bool wide = false)
        {
            byte[] r = Blank(master, wide ? "H2" : "L2", group); Put(r, 6, "B" + code.ToString("D6")); return r;
        }

        // barcode format 1, the one every item points to (H3 41-42). 12 characters, the scale adds the check digit
        public static byte[] Barcode(string master, string group, string layout)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(layout, "^[0-9A-Za-z]{12}$")) throw new ArgumentException("شكل الباركود لازم يكون 12 خانة");
            byte[] r = New(master + "Z3", group); Put(r, 6, "01" + layout); return r;
        }
        // DFS clears the long-barcode versions of format 1 right before it sends the shape itself, so the shape is what prints
        public static List<byte[]> BarcodeSet(string master, string group, string layout)
        {
            byte[] a = Blank(master, "HE", "00"), b = Blank(master, "HE", "00"); Put(a, 6, "00013"); Put(b, 6, "00011");
            return new List<byte[]> { a, b, Barcode(master, group, layout) };
        }
        // name of the section and permission to sell in it, as DFS sends them
        public static List<byte[]> Section(string master, string group, int section, string name)
        {
            string id = section.ToString("D2");
            byte[] a = Blank(master, "ZS", group); Put(a, 6, id); Text(a, 8, 20, name); Put(a, 28, "000"); Put(a, 106, "000");
            byte[] b = Blank(master, "ST", group); Put(b, 6, id);
            byte[] c = Blank(master, "SA", group); Put(c, 6, "0" + section.ToString("D4") + "0");
            return new List<byte[]> { a, b, c };
        }
        // tares 1 to 5 in grams, written twice: short list and long list
        public static byte[] Tares(string master, string group, int[] grams)
        {
            byte[] r = New(master + "Z5", group);
            for (int i = 0; i < 5; i++) { int g = i < grams.Length ? grams[i] : 0; Put(r, 6 + i * 6, (i + 1).ToString() + g.ToString("D5")); Put(r, 38 + i * 9, (i + 1).ToString("D3") + g.ToString("D6")); }
            Put(r, 36, "10"); // marks the long list
            return r;
        }
        // advertising line 1 to 4 on the customer display
        public static byte[] Advert(string master, string group, int line, string text)
        {
            byte[] r = Blank(master, "38", group); Put(r, 6, line.ToString() + "1"); Text(r, 8, 119, text); return r;
        }
        public static byte[] Margins(string master, string group, int code) { byte[] r = New(master + "CW", group); Put(r, 6, code.ToString("D6")); return r; }
        // general options of the scale (the DFS configuration record). It also sets the clock of the scale.
        public static byte[] Options(string master, string group, string body)
        {
            if (body == null || body.Length != 114) throw new ArgumentException("خيارات الميزان ناقصة");
            byte[] r = Blank(master, "ZH", group); Put(r, 6, DateTime.Now.ToString("yyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture)); byte[] b = Arabic.GetBytes(body); Buffer.BlockCopy(b, 0, r, 16, 114); return r;
        }
        // list of 9 secondary currencies; one of them can be printed as a second total
        public static byte[] Currency(string master, string group, string symbol, int rate)
        {
            byte[] r = Blank(master, "LP", group); Put(r, 6, "A0"); string[] n = { symbol, "Y", "Nkr", "L", "E", "$", "SwF", "DKr", "" };
            for (int i = 0; i < 9; i++) { Text(r, 8 + i * 13, 7, n[i]); Put(r, 15 + i * 13, (i == 0 ? rate : 0).ToString("D6")); }
            Put(r, 125, rate > 0 ? "0100" : "0000"); return r;
        }
        // VAT table: up to 5 rates, in hundredths of a percent
        public static byte[] Vat(string master, string group, int[] rates)
        {
            byte[] r = New(master + "Z6", group);
            for (int i = 0; i < 5; i++) { int v = i < rates.Length ? rates[i] : 0; if (v < 0 || v > 9999) throw new ArgumentException("نسبة الضريبة مش صحيحة"); Put(r, 6 + i * 6, (i + 1).ToString() + v.ToString("D5")); }
            return r;
        }
        public class Offer { public int Id; public DateTime From, To; public bool[] Days; }
        // periods of the offers (OT) and the weekdays, Monday first (OD: 0 = the offer runs that day)
        public static List<byte[]> Offers(string master, string group, List<Offer> list)
        {
            byte[] a = New(master + "OT", group), b = New(master + "OD", group); System.Globalization.CultureInfo c = System.Globalization.CultureInfo.InvariantCulture;
            for (int i = 0; i < list.Count && i < 5; i++)
            {
                Offer o = list[i]; if (o.Id < 1 || o.Id > 99 || o.To <= o.From) throw new ArgumentException("وقت العرض مش صحيح");
                Put(a, 6 + i * 22, o.Id.ToString("D2") + o.From.ToString("ddMMyyHHmm", c) + o.To.ToString("ddMMyyHHmm", c));
                string d = ""; for (int k = 0; k < 7; k++) d += o.Days[k] ? "0" : "1"; Put(b, 6 + i * 12, o.Id.ToString("D2") + d);
            }
            return new List<byte[]> { a, b };
        }
        // heading lines of the ticket, format 0: first the old ones are cleared
        public static List<byte[]> Heads(string master, string group, string[] lines)
        {
            byte[] d = Blank(master, "L7", group); Put(d, 6, "B00"); List<byte[]> o = new List<byte[]> { d };
            for (int i = 0; i < lines.Length && i < 10; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                byte[] r = Blank(master, "L7", group); Put(r, 6, "A00" + (i + 1).ToString("D2") + "01000000" + i.ToString() + "0"); Text(r, 21, 60, lines[i]); Put(r, 81, "1"); o.Add(r);
            }
            return o;
        }
        public static List<byte[]> Client(string master, string group, int code, bool active, string name, string full, string address, string city, string tax)
        {
            List<byte[]> o = new List<byte[]>(); byte[] r = null; int at = 0;
            Action start = delegate { r = Blank(master, "C5", group); Put(r, 6, "00" + code.ToString("D6") + (active ? "A" : "B")); at = 15; };
            Action<int, string> put = delegate(int id, string v) { if (string.IsNullOrEmpty(v)) v = " "; int n = Arabic.GetByteCount(v); if (at + 4 + n > Size) { o.Add(r); start(); } Put(r, at, id.ToString("D2") + n.ToString("D2")); Text(r, at + 4, n, v); at += 4 + n; };
            start(); put(1, name); put(2, full); put(3, address); put(4, " "); put(5, city); put(6, tax); put(8, " "); put(9, " "); o.Add(r); return o;
        }
        // types: 1 master, 2 programming, 3 sellers, 4 communications, 5 lists and deletions, 6 menu
        public static byte[] Password(string master, string group, int type, string old, string next)
        {
            if (type < 1 || type > 6 || !System.Text.RegularExpressions.Regex.IsMatch(old, "^[0-9]{0,6}$") || !System.Text.RegularExpressions.Regex.IsMatch(next, "^[0-9]{1,6}$")) throw new ArgumentException("كلمة سر الميزان أرقام بس، لحد 6 أرقام");
            byte[] r = Blank(master, "PW", group); Put(r, 6, type.ToString("D2")); Text(r, 8, 6, old); Text(r, 14, 6, next); return r;
        }
        public class Sale { public string Ticket, Date; public int Seller, Code, Qty, Price; public long Amount; public bool Unit, Return, Void; }
        static string S(string r, int at, int n) { return r.Substring(at, n); }
        static int I(string r, int at, int n) { int v; return int.TryParse(r.Substring(at, n), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0; }
        // sale lines out of one ticket record (types HV, HT and LY)
        public static List<Sale> Sales(string r)
        {
            List<Sale> o = new List<Sale>(); if (r.Length != 130) return o; string t = r.Substring(2, 2);
            string d = r.Substring(120, 10), date = "20" + d.Substring(8, 2) + "-" + d.Substring(6, 2) + "-" + d.Substring(4, 2) + " " + d.Substring(0, 2) + ":" + d.Substring(2, 2);
            Action<string, int, int, int, int, int, int, int, int, int> add = delegate(string tk, int seller, int code, int op, int state, int amount, int qty, int price, int width, int start)
            {
                if (r.Substring(start, width).Trim('0', ' ').Length == 0) return; char k = r[op];
                o.Add(new Sale { Ticket = tk, Date = date, Seller = seller, Code = I(r, code, 6), Unit = k != '0' && k != '4', Return = k == '4' || k == '5' || k == '7', Void = r[state] == '2', Amount = I(r, amount, 9), Qty = I(r, qty, 6), Price = I(r, price, 7) });
            };
            if (t == "HV" && "PQR".IndexOf(r[10]) < 0) for (int k = 0; k < 2; k++) add(S(r, 4, 6), I(r, 30, 6), 41 + k * 39, 47 + k * 39, 48 + k * 39, 49 + k * 39, 64 + k * 39, 70 + k * 39, 39, 41 + k * 39);
            if (t == "HT" && "PQR".IndexOf(r[16]) < 0) add(S(r, 4, 12), I(r, 37, 6), 49, 55, 56, 57, 72, 78, 41, 48);
            if (t == "LY" && "PQR".IndexOf(r[6]) < 0) for (int k = 0; k < 2; k++) add(S(r, 7, 6), I(r, 32, 5), 44 + k * 38, 73 + k * 38, 56 + k * 38, 57 + k * 38, 50 + k * 38, 66 + k * 38, 38, 44 + k * 38);
            return o;
        }
        public class Seller { public int Code, Key; public string Name; }
        public static List<byte[]> Sellers(string master, string group, List<Seller> list)
        {
            List<byte[]> o = new List<byte[]>();
            for (int i = 0; i < list.Count; i += 3)
            {
                byte[] r = New(master + "X5", group);
                for (int k = 0; k < 3 && i + k < list.Count; k++) { Seller v = list[i + k]; Put(r, 6 + k * 33, v.Code.ToString("D5")); Text(r, 11 + k * 33, 26, v.Name); Put(r, 37 + k * 33, v.Key.ToString("D2")); }
                o.Add(r);
            }
            return o;
        }
        // free text lines of an item, 4 lines of 24 characters in a record
        public static List<byte[]> ItemTexts(string master, string group, int code, string[] lines)
        {
            List<byte[]> o = new List<byte[]>(); int n = (lines.Length + 3) / 4;
            for (int i = 0; i < n; i++)
            {
                byte[] r = Blank(master, "H4", group); Put(r, 6, code.ToString("D6") + (i == n - 1 ? "1" : "0") + (i + 1).ToString("D2"));
                for (int k = 0; k < 4; k++) { int at = i * 4 + k; Put(r, 15 + k * 26, at.ToString("D2")); Text(r, 17 + k * 26, 24, at < lines.Length ? lines[at] : ""); }
                o.Add(r);
            }
            return o;
        }

        // name, direct key, price
        // L2 is what DFS sends; H2 is what it sends when "names of 30 characters" is on
        public static byte[] ItemMain(string master, string group, Item a, bool wide = false)
        {
            Check(a);
            byte[] r = New(master + (wide ? "H2" : "L2"), group); int at = wide ? 76 : 88; string more = a.More ?? "";
            Put(r, 6, a.Op);
            Put(r, 7, a.Code.ToString("D6"));
            Put(r, 13, a.Key > 0 ? a.Key.ToString("D3") : "-01");
            if (wide) { Text(r, 16, 30, a.Name); Text(r, 46, 30, more); }
            else
            {
                string[] n = Lines(a.Name);
                if (n[1] != "" && more.Trim() != "") throw new ArgumentException("هاد الصنف إله سطر تاني على الميزان، فخلي الاسم لحد 24 حرف: " + a.Name);
                Text(r, 16, 24, n[0]); Text(r, 40, 48, more.Trim() != "" ? more : n[1]);
            }
            Put(r, at, ((int)Math.Round(a.Price * 100m, MidpointRounding.AwayFromZero)).ToString("D8"));
            Put(r, at + 8, a.Offer.ToString("D8")); Put(r, at + 16, a.Cost.ToString("D8"));
            Spaces(r, at + 24, 3);
            // 9-digit reference stays zero, the rest is blank
            Spaces(r, at + 36, Size - at - 36);
            return r;
        }
    }

    // settings of an item created in this program; the section decides the barcode
    public static class NewItem
    {
        public static byte[] Settings(string master, string group, Item a)
        {
            bool raw = a.Raw != null && a.Raw.Length == 128 && a.Raw.StartsWith("H3");
            if (a.Section < 0 || a.Section > 99 || (a.Section == 0 && !raw)) throw new ArgumentException("رقم القسم لازم يكون بين 1 و 99");
            char[] r = raw ? (master + a.Raw).ToCharArray() : new string('0', Records.Size).ToCharArray();
            Action<int, string> put = delegate(int at, string s) { s.CopyTo(0, r, at, s.Length); };
            put(0, master + "H3" + group); put(6, a.Code.ToString("D6")); put(12, a.Unit ? "1" : "0");
            if (a.Section > 0) put(45, "00" + a.Section.ToString("D2"));
            if (!raw) { put(41, "01"); put(64, new string(' ', 13)); }
            if (a.Expiry >= 0) put(14, a.Expiry.ToString("D6"));
            if (a.Packed >= 0) put(26, a.Packed.ToString("D6"));
            if (a.Tare >= 0) put(32, a.Tare.ToString("D5"));
            if (a.Label >= 0) put(39, a.Label.ToString("D2"));
            if (a.Vat >= 0) put(49, a.Vat.ToString("D2"));
            if (a.OfferId >= 0) put(90, a.OfferId.ToString("D2"));
            return Records.Arabic.GetBytes(r);
        }
    }

    public class ScaleClient
    {
        public string Ip; public int Port = 3000; public string PcIp = ""; public string Master = "00"; public string Group = "50";
        public Action<string> Log = delegate { }; public Action<int> Sent = delegate { }; public bool Cancel;

        public bool TestConnection()
        {
            try
            {
                using (Ping p = new Ping())
                {
                    PingReply r = p.Send(Ip, 2000);
                    Log(r.Status == IPStatus.Success ? "الميزان موجود على الشبكة (" + r.RoundtripTime + " ملي ثانية)" : "الميزان ما رد على فحص الشبكة: " + r.Status);
                }
            }
            catch (Exception e) { Log("فحص الشبكة ما اشتغل: " + Inner(e)); }
            try
            {
                using (Socket s = Connect(false)) { Close(s); }
                Log("المنفذ " + Port + " مفتوح، والميزان قبل الاتصال.");
                return true;
            }
            catch (Exception e) { Log("ما قدرت أفتح اتصال على المنفذ " + Port + ": " + Inner(e)); return false; }
        }

        // Ask the scale for its records. It then dials the PC on TxPort and sends 130-byte records;
        // each one is acknowledged with 0x06. An item list ends with a "PB" record; a full copy just stops.
        public int TxPort = 3001; public bool Complete;
        public List<byte[]> Receive(string what)
        {
            List<byte[]> got = new List<byte[]>(); Complete = false;
            bool full = what == "full"; IPAddress me, scale = IPAddress.Parse(Ip); if (!IPAddress.TryParse(PcIp, out me)) me = IPAddress.Any;
            TcpListener l = new TcpListener(me, TxPort);
            try { l.Start(); }
            catch (SocketException e)
            {
                if (e.SocketErrorCode == SocketError.AddressNotAvailable) throw new InvalidOperationException("عنوان IP الكمبيوتر بالإعدادات (" + PcIp + ") مش عنوان هاد الجهاز. صلّحه وجرّب.");
                throw new InvalidOperationException("منفذ الاستقبال " + TxPort + " مشغول. سكّر DFS و LBS وجرّب مرة تانية.");
            }
            try
            {
                string grp = what == "designs" ? Group : "00"; bool again = false;
            askAgain:
                byte[] ask = new byte[Records.Size]; for (int i = 0; i < ask.Length; i++) ask[i] = (byte)'0';
                byte[] t = Encoding.ASCII.GetBytes(Master + (full ? "KB000202" : what == "designs" ? "PB" + grp + "0010000" : "PB" + grp + "00600")); Buffer.BlockCopy(t, 0, ask, 0, t.Length);
                using (Socket s = ConnectRetry())
                {
                    int n = 0; while (n < ask.Length) n += s.Send(ask, n, ask.Length - n, SocketFlags.None);
                    Thread.Sleep(500); Close(s);
                }
                Log("طلبت " + (full ? "نسخة كاملة" : what == "designs" ? "تصاميم الملصقات" : "الأصناف") + ". بستنى الميزان يتصل على " + PcIp + ":" + TxPort + ".");
                DateTime last = DateTime.UtcNow;
                while (!Complete)
                {
                    if (Cancel) throw new InvalidOperationException("وقّفت الاستقبال. ما انحفظ إشي.");
                    if ((DateTime.UtcNow - last).TotalSeconds > (got.Count == 0 ? 25 : 12))
                    {
                        if (got.Count > 0 || again || full) break;
                        again = true; grp = grp == "00" ? Group : "00"; Log("الميزان ما رد. بجرب الطريقة التانية."); goto askAgain;
                    }
                    if (!l.Pending()) { Thread.Sleep(30); continue; }
                    using (Socket s = l.AcceptSocket())
                    {
                        if (!((IPEndPoint)s.RemoteEndPoint).Address.Equals(scale)) { Close(s); continue; }
                        if (got.Count == 0) Log("الميزان اتصل، وعم ببعت.");
                        last = DateTime.UtcNow; s.NoDelay = true;
                        byte[] r = new byte[Records.Size]; int n = 0;
                        while (!Complete)
                        {
                            if (Cancel) throw new InvalidOperationException("وقّفت الاستقبال. ما انحفظ إشي.");
                            if (!s.Poll(200000, SelectMode.SelectRead)) { if ((DateTime.UtcNow - last).TotalSeconds > 12) break; continue; }
                            int k; try { k = s.Receive(r, n, r.Length - n, SocketFlags.None); } catch (SocketException) { break; }
                            if (k <= 0) break;
                            n += k; last = DateTime.UtcNow; if (n < r.Length) continue;
                            n = 0; try { s.Send(new byte[] { 6 }); } catch (SocketException) { }
                            if (!full && r[2] == 'P' && r[3] == 'B') { Complete = true; break; }
                            got.Add((byte[])r.Clone()); Sent(got.Count);
                        }
                        Close(s); last = DateTime.UtcNow;
                    }
                }
            }
            finally { l.Stop(); }
            if (got.Count == 0 && !Complete) throw new InvalidOperationException("الميزان ما بعت إشي. اتأكد إن عنوان الكمبيوتر المكتوب على الميزان هو " + PcIp + " والمنفذ " + TxPort + "، وإن ويندوز سامح للبرنامج بالشبكة.");
            if (full) Complete = true;
            return got;
        }

        // Ask for the sales the scale has not handed over yet. It ends with a RES record that repeats our number.
        public List<byte[]> Sales()
        {
            List<byte[]> got = new List<byte[]>(); IPAddress me, scale = IPAddress.Parse(Ip); if (!IPAddress.TryParse(PcIp, out me)) me = IPAddress.Any;
            string id = new Random().Next(1, 999999).ToString("D6"); TcpListener l = new TcpListener(me, TxPort);
            try { l.Start(); } catch (SocketException) { throw new InvalidOperationException("منفذ الاستقبال " + TxPort + " مشغول، أو عنوان الكمبيوتر بالإعدادات غلط."); }
            try
            {
                using (Socket c = ConnectRetry())
                {
                    byte[] ask = new byte[Records.Size]; for (int i = 0; i < ask.Length; i++) ask[i] = (byte)'0';
                    byte[] t = Encoding.ASCII.GetBytes(Master + "P0" + Group + "ASK000000" + id); Buffer.BlockCopy(t, 0, ask, 0, t.Length);
                    int n = 0; while (n < ask.Length) n += c.Send(ask, n, ask.Length - n, SocketFlags.None);
                    Log("طلبت المبيعات. بستنى الميزان يتصل.");
                    DateTime last = DateTime.UtcNow; bool end = false;
                    while (!end)
                    {
                        if (Cancel) break;
                        if ((DateTime.UtcNow - last).TotalSeconds > (got.Count == 0 ? 40 : 20)) break;
                        if (!l.Pending()) { Thread.Sleep(30); continue; }
                        using (Socket s = l.AcceptSocket())
                        {
                            if (!((IPEndPoint)s.RemoteEndPoint).Address.Equals(scale)) { Close(s); continue; }
                            byte[] r = new byte[Records.Size]; n = 0; last = DateTime.UtcNow; s.NoDelay = true;
                            while (!end)
                            {
                                if (Cancel) break;
                                if (!s.Poll(200000, SelectMode.SelectRead)) { if ((DateTime.UtcNow - last).TotalSeconds > 20) break; continue; }
                                int k; try { k = s.Receive(r, n, r.Length - n, SocketFlags.None); } catch (SocketException) { break; }
                                if (k <= 0) break; n += k; last = DateTime.UtcNow; if (n < r.Length) continue;
                                n = 0; string x = Encoding.ASCII.GetString(r);
                                if (x.Substring(2, 2) != "P0") { got.Add((byte[])r.Clone()); Keep((byte[])r.Clone()); Sent(got.Count); }
                                try { s.Send(new byte[] { 6 }); } catch (SocketException) { }
                                if (x.Substring(2, 2) == "P0" && x.Substring(6, 3) == "RES" && x.Substring(15, 6) == id) end = true;
                            }
                            Close(s); last = DateTime.UtcNow;
                        }
                    }
                    Close(c); Complete = end;
                    if (!end && got.Count == 0 && !Cancel) throw new InvalidOperationException("الميزان ما رد على طلب المبيعات. اتأكد من عنوان الكمبيوتر على الميزان ومن سماح ويندوز.");
                }
            }
            finally { l.Stop(); }
            return got;
        }
        public Action<byte[]> Keep = delegate { };

        public Action Connected = delegate { };

        public void Send(params byte[][] records)
        {
            foreach (byte[] r in records) if (r.Length != Records.Size) throw new InvalidOperationException("Bad record size");
            using (Socket s = ConnectRetry())
            {
                Connected();
                int n = 0;
                foreach (byte[] r in records)
                {
                    int sent = 0;
                    while (sent < r.Length) sent += s.Send(r, sent, r.Length - sent, SocketFlags.None);
                    n++;
                    Sent(n);
                    if (Cancel) throw new InvalidOperationException("وقّفت الإرسال بالنص. ابعت كمان مرة عشان توصل كل الأصناف.");
                    Thread.Sleep(40);
                }
                ReadReply(s);
                Close(s);
            }
        }

        // The scale refuses while it is in a menu or still closing the last connection.
        Socket ConnectRetry()
        {
            for (int i = 1; ; i++)
            {
                try { return Connect(true); }
                catch (SocketException e)
                {
                    if (e.SocketErrorCode != SocketError.ConnectionRefused || i == 6 || Cancel) throw;
                    Log("الميزان رفض الاتصال (محاولة " + i + " من 6). ارجع لشاشة الوزن على الميزان، بجرب كمان 5 ثواني.");
                    Thread.Sleep(5000);
                }
            }
        }

        // DFS connects from port 3000 on the PC. Do the same, and fall back to a free port.
        Socket Connect(bool likeDfs)
        {
            if (likeDfs)
            {
                try { return Open(Port); }
                catch (SocketException e)
                {
                    if (e.SocketErrorCode != SocketError.AddressAlreadyInUse && e.SocketErrorCode != SocketError.AccessDenied && e.SocketErrorCode != SocketError.AddressNotAvailable) throw;
                    Log("منفذ الكمبيوتر " + Port + " مشغول أو العنوان غلط (" + e.SocketErrorCode + ")، بجرب منفذ تاني.");
                }
            }
            return Open(0);
        }

        Socket Open(int localPort)
        {
            Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                s.NoDelay = true; s.SendTimeout = 5000; s.ReceiveTimeout = 1500;
                if (localPort != 0)
                {
                    IPAddress a; if (!IPAddress.TryParse(PcIp, out a)) a = IPAddress.Any;
                    s.Bind(new IPEndPoint(a, localPort));
                }
                IAsyncResult ar = s.BeginConnect(new IPEndPoint(IPAddress.Parse(Ip), Port), null, null);
                if (!ar.AsyncWaitHandle.WaitOne(5000)) throw new SocketException((int)SocketError.TimedOut);
                s.EndConnect(ar);
                return s;
            }
            catch { s.Close(); throw; }
        }

        void ReadReply(Socket s)
        {
            byte[] b = new byte[1024];
            try
            {
                int n = s.Receive(b);
                if (n > 0) Log("الميزان رد: " + Records.Arabic.GetString(b, 0, n).Trim());
                else Log("الميزان سكّر الاتصال بعد ما استلم.");
            }
            catch (SocketException e)
            {
                if (e.SocketErrorCode == SocketError.TimedOut || e.SocketErrorCode == SocketError.WouldBlock) Log("الميزان ما بعت رد مكتوب. اتأكد من شاشته.");
                else throw;
            }
        }
        static void Close(Socket s) { try { s.Shutdown(SocketShutdown.Both); } catch { } s.Close(); }
        public static string Inner(Exception e)
        {
            while (e.InnerException != null) e = e.InnerException;
            SocketException x = e as SocketException;
            if (x != null && x.SocketErrorCode == SocketError.ConnectionRefused) return "الميزان موجود على الشبكة بس رفض الاتصال (ConnectionRefused). ما انبعت إشي.";
            return x != null ? x.SocketErrorCode + " - " + x.Message : e.Message;
        }
    }
}
