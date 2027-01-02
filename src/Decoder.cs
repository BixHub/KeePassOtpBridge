// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using KeePassLib.Security;
using System.Runtime.CompilerServices;
[assembly:InternalsVisibleTo("BridgeTests")]
[assembly:System.Reflection.AssemblyTitle(OtpBridge.Ui.ProductName)]
[assembly:System.Reflection.AssemblyVersion("2.1.2.0")]
[assembly:System.Reflection.AssemblyFileVersion("2.1.2.0")]
[assembly:System.Reflection.AssemblyInformationalVersion("2.1.2")]
namespace OtpBridge
{
internal sealed class Refusal : Exception
{
    internal Refusal(string reason) : base(reason)
    {
    }
    internal static void Require(bool ok, string why = null)
    {
        if (!ok)
            throw new Refusal(why ?? I18n.T("Bitte einen Google-Export oder einen TOTP-Einrichtungs-QR verwenden.",
                                            "Use a Google export or a TOTP setup QR code."));
    }
}
internal sealed class Account
{
    internal string Issuer, Name, Algorithm;
    internal int Length, Period = 30;
    internal ProtectedString Key;
    internal string Label
    {
        get {
            return (Issuer.Length > 0 ? Issuer + "   ·   " : "") + Name;
        }
    }
}
internal sealed class Page
{
    internal int Index, Total;
    internal ulong Id, Version;
    internal readonly List<Account> Accounts = new List<Account>();
}
internal sealed class Batch
{
    readonly SortedDictionary<int, Page> pages = new SortedDictionary<int, Page>();
    internal int Count
    {
        get {
            return pages.Count;
        }
    }
    internal int Total
    {
        get {
            return Count == 0 ? 0 : pages.Values.First().Total;
        }
    }
    internal string Missing
    {
        get { return String.Join(", ", Enumerable.Range(1,Total).Where(i=>!pages.ContainsKey(i-1))); }
    }
    internal bool Complete
    {
        get {
            return Count > 0 && Count == Total;
        }
    }
    internal List<Account> All
    {
        get {
            Refusal.Require(Complete, I18n.T("Export unvollständig.", "Incomplete export."));
            return pages.Values.SelectMany(p => p.Accounts).ToList();
        }
    }
    internal bool Add(Page page)
    {
        if (Count > 0)
        {
            Refusal.Require(Total == page.Total && pages.Values.First().Id == page.Id &&
                            pages.Values.First().Version == page.Version,
                            I18n.T("Anderer Export. Bitte zuerst die Vorschau verwerfen.",
                                    "This QR code belongs to a different export. Discard the preview first."));
        }
        if (pages.ContainsKey(page.Index))
            return false;
        pages.Add(page.Index, page);
        return true;
    }
}
// Strict, bounded decoder for Google's MigrationPayload v1/v2, not a general URL reader.
internal static partial class Decoder
{
    internal static Page Frame(Bitmap frame)
    {
        bool possible;
        return Frame(frame, out possible);
    }
    // Read the unmodified full frame first. A square retry suppresses background
    // clutter, restores edge contrast and samples small QR modules more densely.
    internal static Page Frame(Bitmap frame, out bool possible)
    {
        bool hit = false;
        var r = new ZXing.BarcodeReader();
        r.Options.PossibleFormats = new[] { ZXing.BarcodeFormat.QR_CODE };
        r.Options.TryHarder = true;
        r.Options.TryInverted = true;
        r.ResultPointFound += p => { if (p != null) hit = true; };
        var src = new ZXing.BitmapLuminanceSource(frame);
        var pixels = src.Matrix;
        try
        {
            var qr = r.Decode(src);
            int side = Math.Min(1080, Math.Min(src.Width, src.Height));
            if (qr == null && side >= 128 && HasContrast(pixels))
            {
                qr = Retry(r, pixels, src.Width, src.Height, side, 1);
                if (qr == null && side <= 800)
                    qr = Retry(r, pixels, src.Width, src.Height, side, 2);
            }
            possible = hit;
            return qr == null ? null : Parse(qr.Text);
        }
        finally { Array.Clear(pixels, 0, pixels.Length); }
    }
    static bool HasContrast(byte[] a)
    {
        int low = 255, high = 0;
        for (int i = 0; i < a.Length; i += 13)
        {
            if (a[i] < low) low = a[i];
            if (a[i] > high) high = a[i];
            if (high - low >= 24) return true;
        }
        return false;
    }
    static ZXing.Result Retry(ZXing.BarcodeReader reader, byte[] raw, int width, int height, int side, int scale)
    {
        int n = side * scale;
        var pixels = new byte[n * n];
        int left = (width - side) / 2, top = (height - side) / 2;
        try
        {
            for (int y = 0; y < side; ++y)
            {
                int i = (top + y) * width + left, j = y * scale * n;
                for (int x = 0; x < side; ++x, ++i, j += scale)
                {
                    int v = raw[i];
                    if (x != 0 && x < side - 1 && y != 0 && y < side - 1)
                        v += (4 * v - raw[i-1] - raw[i+1] - raw[i-width] - raw[i+width]) * 7 / 4;
                    byte value = (byte)Math.Max(0, Math.Min(255, v));
                    pixels[j] = value;
                    if (scale == 2) pixels[j+1] = pixels[j+n] = pixels[j+n+1] = value;
                }
            }
            return reader.Decode(pixels, n, n, ZXing.RGBLuminanceSource.BitmapFormat.Gray8);
        }
        finally { Array.Clear(pixels, 0, pixels.Length); }
    }
    internal static Page Parse(string uri)
    {
        byte[] raw = null;
        try
        {
            if(uri!=null && uri.StartsWith(SetupPrefix,StringComparison.OrdinalIgnoreCase)) return Setup(uri);
            const string p = "otpauth-migration://offline?data=";
            Refusal.Require(uri != null && uri.Length <= 8192 && uri.StartsWith(p, StringComparison.Ordinal));
            string data = Uri.UnescapeDataString(uri.Substring(p.Length));
            Refusal.Require(data.Length > 0 && data.Length <= 4096 && !data.Any(Char.IsWhiteSpace));
            raw = Convert.FromBase64String(data);
            var rd = new Reader(raw);
            var page = new Page();
            ulong version = 0;
            while (rd.More)
            {
                switch (rd.Tag(true))
                {
                case 10:
                    Refusal.Require(page.Accounts.Count < 100);
                    page.Accounts.Add(ParseAccount(rd.Block(2048)));
                    break;
                case 16:
                    version = rd.Number();
                    break;
                case 24:
                    page.Total = (int)rd.Number();
                    break;
                case 32:
                    page.Index = (int)rd.Number();
                    break;
                case 40:
                    page.Id = rd.Number();
                    break;
                default:
                    throw new Refusal(I18n.T("Unbekannte Exportfelder. Keine Übernahme.", "Unknown export fields. Nothing imported."));
                }
            }
            Refusal.Require((version == 1 || version == 2) && page.Accounts.Count > 0 && page.Total >= 1 && page.Total <= 64 &&
                            page.Index < page.Total);
            page.Version = version;
            return page;
        }
        catch (Refusal)
        {
            throw;
        }
        catch (Exception)
        {
            throw new Refusal(I18n.T("Ungültiger QR-Inhalt. Keine Übernahme.", "Invalid QR code data. Nothing imported."));
        }
        finally
        {
            if (raw != null)
                Array.Clear(raw, 0, raw.Length);
        }
    }
    static Account ParseAccount(byte[] bytes)
    {
        byte[] key = null;
        try
        {
            var r = new Reader(bytes);
            var a = new Account { Issuer = "", Name = "" };
            ulong mode = 0, alg = 0, digits = 0, counter = 0;
            while (r.More)
            {
                int tag = r.Tag(false);
                switch (tag)
                {
                case 10:
                    key = r.Block(256);
                    break;
                case 18:
                    a.Name = r.Label();
                    break;
                case 26:
                    a.Issuer = r.Label();
                    break;
                case 32:
                    alg = r.Number();
                    break;
                case 40:
                    digits = r.Number();
                    break;
                case 48:
                    mode = r.Number();
                    break;
                case 56:
                    counter = r.Number();
                    break;
                case 66: // optional uniqueId (field 8, wire type 2); never use for matching or storage
                    r.SkipIdentifier();
                    break;
                default:
                    throw new Refusal(String.Format(System.Globalization.CultureInfo.InvariantCulture,
                        I18n.T("Unbekanntes Kontofeld (K{0}/{1}). Keine Übernahme.",
                                "Unknown account field (K{0}/{1}). Nothing imported."), tag >> 3, tag & 7));
                }
            }
            Refusal.Require(mode == 2 && counter == 0,
                            I18n.T("Nur zeitbasierte TOTP-Konten. Bitte HOTP separat lassen.",
                                    "Only time-based TOTP accounts are supported. Keep HOTP accounts separate."));
            Refusal.Require(key != null && key.Length >= 10 && alg >= 1 && alg <= 3 &&
                            (digits == 1 || digits == 2));
            a.Length = digits == 1 ? 6 : 8;
            a.Algorithm = new[] { "", "HMAC-SHA-1", "HMAC-SHA-256", "HMAC-SHA-512" }[(int)alg];
            int colon = a.Name.IndexOf(':');
            if (colon > 0)
            {
                string prefix = a.Name.Substring(0, colon).Trim();
                if (a.Issuer == "")
                    a.Issuer = prefix;
                if (String.Equals(prefix, a.Issuer, StringComparison.OrdinalIgnoreCase))
                    a.Name = a.Name.Substring(colon + 1).Trim();
            }
            Refusal.Require(a.Name.Length > 0);
            a.Key = Base32(key);
            return a;
        }
        finally
        {
            if (key != null)
                Array.Clear(key, 0, key.Length);
            Array.Clear(bytes, 0, bytes.Length);
        }
    }
    static ProtectedString Base32(byte[] key)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        byte[] result = new byte[((key.Length + 4) / 5) * 8];
        int j = 0, bits = 0, acc = 0;
        try
        {
            foreach (byte b in key)
            {
                acc = (acc << 8) | b;
                bits += 8;
                while (bits >= 5)
                {
                    bits -= 5;
                    result[j++] = (byte)alphabet[(acc >> bits) & 31];
                }
                acc &= (1 << bits) - 1;
            }
            if (bits > 0)
                result[j++] = (byte)alphabet[acc << (5 - bits)];
            while (j < result.Length)
                result[j++] = (byte)'=';
            return new ProtectedString(true, result);
        }
        finally
        {
            Array.Clear(result, 0, result.Length);
        }
    }
    sealed class Reader
    {
        readonly byte[] data;
        int at;
        readonly HashSet<int> fields = new HashSet<int>();
        internal Reader(byte[] value)
        {
            data = value;
        }
        internal bool More
        {
            get {
                return at < data.Length;
            }
        }
        internal ulong Number()
        {
            ulong n = 0;
            for (int i = 0; i < 10; i++)
            {
                Refusal.Require(More);
                byte b = data[at++];
                Refusal.Require(i != 9 || b <= 1);
                n |= (ulong)(b & 127) << (7 * i);
                if (b < 128)
                    return n;
            }
            throw new Refusal(I18n.T("Ungültige Kodierung.", "Invalid encoding."));
        }
        internal int Tag(bool top)
        {
            int tag = (int)Number();
            Refusal.Require((top && tag == 10) || fields.Add(tag >> 3));
            return tag;
        }
        internal byte[] Block(int max)
        {
            int n = (int)Number();
            Refusal.Require(n <= max && n <= data.Length - at);
            var b = new byte[n];
            Buffer.BlockCopy(data, at, b, 0, n);
            at += n;
            return b;
        }
        internal void SkipIdentifier()
        {
            int n = (int)Number();
            Refusal.Require(n <= 512 && n <= data.Length - at);
            new UTF8Encoding(false, true).GetCharCount(data, at, n);
            at += n;
        }
        internal string Label()
        {
            string s = new UTF8Encoding(false, true).GetString(Block(512));
            Refusal.Require(s.Length <= 200 && !s.Any(c => Char.IsControl(c) || c == '{' || c == '}' ||
                                                           Char.GetUnicodeCategory(c) ==
                                                               System.Globalization.UnicodeCategory.Format ||
                                                           Char.IsSeparator(c) && c != ' '));
            return s.Trim();
        }
    }
}
}