// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;
using KeePassLib;
using KeePassLib.Keys;
using KeePassLib.Security;
using KeePassLib.Serialization;
using KeePass.Util.Spr;
using OtpBridge;
using System.Security.Cryptography;
using System.Reflection;
using KeePass.Plugins;
partial class Tests
{
    static int passed;
    static string Expected(long seconds, byte[] key, int digits)
    {
        var b = BitConverter.GetBytes(seconds / 30);
        if (BitConverter.IsLittleEndian)
            Array.Reverse(b);
        using (HMAC mac = digits == 6 ? (HMAC) new HMACSHA1(key) : new HMACSHA256(key))
        {
            byte[] h = mac.ComputeHash(b);
            int p = h[h.Length - 1] & 15;
            int v = ((h[p] & 127) << 24) | (h[p + 1] << 16) | (h[p + 2] << 8) | h[p + 3];
            return digits == 6 ? (v % 1000000).ToString("D6") : (v % 100000000).ToString("D8");
        }
    }
    static bool SameCode(PwEntry e, PwDatabase db, byte[] k, int digits)
    {
        long t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string native = SprEngine.Compile("{TIMEOTP}", new SprContext(e, db, SprCompileFlags.All));
        return native == Expected(t, k, digits) ||
               native == Expected(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), k, digits);
    }
    sealed class DummyHost : System.Runtime.Remoting.Proxies.RealProxy
    {
        internal readonly KeePass.UI.ColumnProviderPool Pool=new KeePass.UI.ColumnProviderPool();
        internal readonly KeePass.App.Configuration.AceCustomConfig Settings=new KeePass.App.Configuration.AceCustomConfig();
        internal KeePass.Forms.MainForm Window;
        internal PwDatabase Db;
        internal DummyHost() : base(typeof(IPluginHost))
        {
        }
        public override System.Runtime.Remoting.Messaging.IMessage Invoke(
            System.Runtime.Remoting.Messaging.IMessage m)
        {
            var req=(System.Runtime.Remoting.Messaging.IMethodCallMessage)m;
            object value;
            switch(req.MethodName) {
                case "get_MainWindow":value=Window;break;
                case "get_ColumnProviderPool":value=Pool;break;
                case "get_CustomConfig":value=Settings;break;
                case "get_Database":value=Db;break;
                default:throw new InvalidOperationException("unexpected host action");
            }
            return new System.Runtime.Remoting.Messaging.ReturnMessage(value,null,0,req.LogicalCallContext,req);
        }
    }
    static void Loader()
    {
        var type = typeof(Plugin).Assembly.GetType("KeePass.Plugins.PluginManager", true);
        var probe = type.GetMethod("CheckCompatibilityPriv", BindingFlags.NonPublic | BindingFlags.Static);
        try { probe.Invoke(null, new object[] { new OtpBridgeExt() }); }
        catch (TargetInvocationException ex) { throw ex.GetBaseException(); }
        Check(probe.ReturnType == typeof(void), "uncached KeePass 2.61 compatibility check");
        object pm = Activator.CreateInstance(type, true);
        var dummy=new DummyHost();
        using(var mw=new KeePass.Forms.MainForm()) {
        dummy.Window=mw;
        type.GetMethod("Initialize").Invoke(pm, new object[] { dummy.GetTransparentProxy() });
        string dll = typeof(OtpBridgeExt).Assembly.Location;
        type.GetMethod("LoadPlugin").Invoke(pm, new object[] { dll, null, null, false });
        var plugins = ((System.Collections.IEnumerable)pm).Cast<object>().ToArray();
        Check(plugins.Length == 1, "KeePass PluginManager loads OtpBridge by file name");
        Check(dummy.Pool.GetColumnNames().Contains("2FA") && dummy.Pool.SupportsCellAction("2FA"),"KeePass provider registered with double-click support");
        type.GetMethod("UnloadAllPlugins").Invoke(pm, null);
        Check(!dummy.Pool.GetColumnNames().Contains("2FA"),"registered column removed on plugin unload");
        }
    }
    static T Find<T>(Control parent, string name) where T:Control
    {
        return (T)parent.Controls.Find(name,true).Single();
    }
    static void Press(Control parent, string name)
    {
        var b = Find<Button>(parent,name);
        if (!b.Enabled || !b.Visible) throw new Exception("Unavailable: "+name);
        b.PerformClick(); Application.DoEvents();
    }
    static void PictureTest()
    {
        var db = new PwDatabase(); var key = new CompositeKey(); key.AddUserKey(new KcpPassword("test-only"));
        string dir=Path.Combine(Path.GetTempPath(),"BridgePicture-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path=Path.Combine(dir,"Local.kdbx"); db.New(IOConnectionInfo.FromPath(path),key);db.Save(null);
        using(var w=new Wizard(db)) {
            w.Show(); Application.DoEvents();
            Check(w.Controls.Find("openImage",true).Length==1,"image-file action present without webcam");
            var read=typeof(Wizard).GetMethod("ReadPicture",BindingFlags.NonPublic|BindingFlags.Instance);
            string first=Path.Combine(dir,"first.png"), second=Path.Combine(dir,"second.jpg");
            using(var src=Fixture.Image(Fixture.DemoPage(0)))src.Save(first,System.Drawing.Imaging.ImageFormat.Png);
            using(var src=Fixture.Image(Fixture.DemoPage(1)))src.Save(second,System.Drawing.Imaging.ImageFormat.Jpeg);
            var before=File.ReadAllBytes(first);
            read.Invoke(w,new object[]{first}); Application.DoEvents();
            Check(w.PreviewCount==0 && !w.ReadyToCommit && !w.CameraRunning && File.ReadAllBytes(first).SequenceEqual(before),"PNG page one waits; file unmodified");
            read.Invoke(w,new object[]{second}); Application.DoEvents();
            Check(w.PreviewCount==2 && !w.ReadyToCommit && !db.Modified && Directory.GetFiles(dir).Length==3,"JPEG page two joins preview, no output files or implicit check");
            Press(w,"discard"); File.Delete(first);File.Delete(second);
        }
        db.Close(); File.Delete(path); Directory.Delete(dir);
    }
    static void MismatchTest()
    {
        var db = new PwDatabase(); var key = new CompositeKey(); key.AddUserKey(new KcpPassword("test-only"));
        string dir=Path.Combine(Path.GetTempPath(),"BridgeMap-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        string path=Path.Combine(dir,"Local.kdbx"); var io=IOConnectionInfo.FromPath(path);db.New(io,key);
        var atlas = new PwEntry(true,true); db.RootGroup.AddEntry(atlas,true);
        atlas.Strings.Set("Title",new ProtectedString(false,"Atlas"));
        atlas.Strings.Set("UserName",new ProtectedString(false,"alias"));
        var other = new PwEntry(true,true);db.RootGroup.AddEntry(other,true);
        other.Strings.Set("Title",new ProtectedString(false,"Other"));db.Save(null);
        string picture=Path.Combine(dir,"setup.png"); string backup;
        using(var src=Fixture.Image("otpauth://totp/Atlas%3Aalex%40example.invalid?issuer=Atlas&secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ"))src.Save(picture,System.Drawing.Imaging.ImageFormat.Png);
        using(var w=new Wizard(db)) {
            w.Show();Application.DoEvents();
            typeof(Wizard).GetMethod("ReadPicture",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(w,new object[]{picture});
            Application.DoEvents();
            var table=w.Controls.OfType<ListView>().Single();
            Check(w.PreviewCount==1 && w.ProposedCount==0,"title alone cannot silently match a different login");
            Press(w,"editTarget"); Find<TextBox>(w,"query").Text="alias"; Application.DoEvents();
            var list=Find<ListView>(w,"matches");list.Items[0].Selected=true;Application.DoEvents();
            Check(Find<Label>(w,"info").Text.Contains("Benutzername weicht ab"),"picker warns before choosing a different login");
            Press(w,"useTarget");
            Check(table.Items[0].SubItems[1].Text=="Prüfen" && !table.Items[0].Checked,"mismatch visibly flagged before approval");
            table.Items[0].Checked=true;Application.DoEvents(); Press(w,"review");
            string summary=Find<TextBox>(w,"summary").Text;
            Check(summary.Contains("Benutzername weicht ab") && summary.Contains("alias") && summary.Contains("alex@example.invalid") &&
                  !summary.Contains("GEZDG") && !db.Modified,"review makes user mismatch explicit without displaying seed");
            Press(w,"confirm");backup=w.BackupPath; Check(w.Applied && db.Modified,"explicit manual override only after confirmation");
        }
        db.Save(null);db.Close();db.Open(io,key,null);
        Check(SameCode(db.RootGroup.FindEntry(atlas.Uuid,true),db,Fixture.Key,6) && !Vault.HasOtp(db.RootGroup.FindEntry(other.Uuid,true)),
              "setup PNG through filter and approval: only intended entry produces code after reopen");
        db.Close(); File.Delete(picture);File.Delete(backup); File.Delete(path);Directory.Delete(dir);
    }
    static void PickerTest()
    {
        var db = new PwDatabase(); var key = new CompositeKey(); key.AddUserKey(new KcpPassword("test-only"));
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")+".kdbx");
        db.New(IOConnectionInfo.FromPath(path),key); db.RootGroup.Name="Tresor";
        var work = new PwGroup(true,true,"Arbeit",PwIcon.Folder); db.RootGroup.AddGroup(work,true);
        var child = new PwGroup(true,true,"Cloud",PwIcon.Folder); work.AddGroup(child,true);
        var home = new PwGroup(true,true,"Privat",PwIcon.Folder); db.RootGroup.AddGroup(home,true);
        foreach(var g in new[]{child,home,work}) {
            var e = new PwEntry(true,true); g.AddEntry(e,true);
            e.Strings.Set("Title",new ProtectedString(false,"Orion"));
            e.Strings.Set("UserName",new ProtectedString(false,"alex@example.invalid"));
            e.Strings.Set("URL",new ProtectedString(false,"https://portal.example.invalid/?token=notforsearch"));
            e.Strings.Set("Password",new ProtectedString(true,"notforsearch"));
            if(g==work) e.Strings.Set("otp",new ProtectedString(true,"reserved"));
        }
        db.Save(null);
        using(var w=new Wizard(db, true)) {
            w.Show(); Application.DoEvents();
            w.Received(Decoder.Parse(Fixture.Page(0,1,7,Fixture.Item("Orion","alex@example.invalid"))));
            Application.DoEvents();
            var rows=w.Controls.OfType<ListView>().Single();
            Check(w.ProposedCount==0 && !rows.Items[0].Checked,"ambiguous same account stays unresolved");
            Check(w.Controls.Find("editTarget",true).Length==1,"inline destination picker available instead of dropdown");
            Press(w,"editTarget");
            var q=Find<TextBox>(w,"query"); var tree=Find<TreeView>(w,"folders"); var list=Find<ListView>(w,"matches");
            Check(list.Items.Count==2 && !Find<Button>(w,"useTarget").Enabled,"OTP entries excluded, no implicit first result");
            q.Text="ORION portal ALEX"; Application.DoEvents();
            Check(list.Items.Count==2,"case-insensitive terms combine across name, host and user");
            tree.SelectedNode=tree.Nodes[0].Nodes.Cast<TreeNode>().Single(n=>n.Text=="Arbeit"); Application.DoEvents();
            Check(list.Items.Count==1 && list.Items[0].SubItems[2].Text.Contains("Cloud"),"parent filter includes children but not siblings");
            list.Items[0].Selected=true; Application.DoEvents();
            q.Text="notforsearch"; Application.DoEvents();
            Check(list.Items.Count==0 && !Find<Button>(w,"useTarget").Enabled,"password and URL query not searchable; stale selection cleared");
            q.Text="cloud"; Application.DoEvents(); list.Items[0].Selected=true; Application.DoEvents();
            Press(w,"useTarget");
            Check(rows.Items[0].SubItems[4].Text.Contains("Cloud") && !rows.Items[0].Checked && !db.Modified,"filtered selection uses correct identity and does not check row");
            rows.Items[0].Checked=true; Press(w,"editTarget");
            Check(list.SelectedItems.Count==1 && list.SelectedItems[0].SubItems[2].Text.Contains("Cloud"),"current destination highlighted on reopen");
            q.Text="Privat"; Application.DoEvents(); Press(w,"cancelPicker");
            Check(rows.Items[0].Checked && rows.Items[0].SubItems[4].Text.Contains("Cloud") && w.ReadyToCommit,"cancel search leaves the selected destination and consent unchanged");
            Press(w,"review");var reviewText=Find<TextBox>(w,"summary");var summary=reviewText.Text;
            Check(summary.Contains("Wechsellaufwerk") && reviewText.Parent.Controls.OfType<Label>().Any(l =>
                  l.Visible && l.Text.Contains(@"%LOCALAPPDATA%\OtpBridge\Backups")),
                  "removable review discloses persistent local backup before confirmation");
            Check(summary.Contains("Ordner:") && summary.Contains("Cloud") && !summary.Contains("notforsearch") && !summary.Contains("#"),"review uses labeled lines, no UUID clutter or private query");
            Press(w,"discard");
        }
        db.Close(); File.Delete(path);
    }
    static void TestDialog()
    {
        var k = new CompositeKey();
        k.AddUserKey(new KcpPassword("Demo-only-not-for-use"));
        var db = new PwDatabase();
        db.New(IOConnectionInfo.FromPath(
                   Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".kdbx")),
               k);
        db.RootGroup.Name = "Demo";
        var e = new PwEntry(true, true);
        e.Strings.Set("Title", new ProtectedString(false, "Atlas"));
        e.Strings.Set("UserName", new ProtectedString(false, "demo@example.invalid"));
        db.RootGroup.AddEntry(e, true);
        db.Save(null);
        string dialogFixture = db.IOConnectionInfo.Path;
        Check(!db.Modified, "clean temporary dialog fixture");
        using (var scan = new Wizard(db))
        using (var camera = new Camera())
        {
            scan.Show(); Application.DoEvents();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var ty = typeof(Wizard);
            ty.GetField("camera",flags).SetValue(scan,camera);
            ty.GetField("until",flags).SetValue(scan,DateTime.UtcNow.AddSeconds(44));
            var timer = (Timer)ty.GetField("tick",flags).GetValue(scan);
            typeof(Timer).GetMethod("OnTick",flags).Invoke(timer,new object[]{EventArgs.Empty});
            var status = (Label)ty.GetField("status",flags).GetValue(scan);
            Check(!scan.CameraRunning && status.Text.Contains("Kein Kamerabild") && !db.Modified,
                  "no-frame watchdog distinguishes missing stream and stops it");
            scan.Close();
        }
        using (var scan = new Wizard(db))
        using (var camera = new Camera())
        {
            scan.Show(); Application.DoEvents();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var ty = typeof(Wizard);
            ty.GetField("camera", flags).SetValue(scan,camera);
            ty.GetField("until", flags).SetValue(scan,DateTime.UtcNow.AddSeconds(60));
            var send = ty.GetMethod("SendFrame",flags);
            camera.Deliver = (sender,img,page,error) => send.Invoke(scan,new object[]{sender,img,page,error});
            var deliver = typeof(Camera).GetMethod("Frame", flags);
            var status = (Label)ty.GetField("status",flags).GetValue(scan);
            using (var blank = new Bitmap(1280,720))
                deliver.Invoke(camera,new object[]{null,new AForge.Video.NewFrameEventArgs(blank)});
            Application.DoEvents();
            Check(status.Text.Contains("1280") && status.Text.Contains("720") && status.Text.Contains("Bild 1") &&
                  scan.CameraRunning && !scan.ReadyToCommit, "blank frame updates visible resolution and scan counter");
            System.Threading.Thread.Sleep(230);
            using (var image = new Bitmap(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Scanner-dicht.png")))
                deliver.Invoke(camera,new object[]{null,new AForge.Video.NewFrameEventArgs(image)});
            Application.DoEvents();
            Check(!scan.CameraRunning && !scan.ReadyToCommit && status.Text.Contains("1 von 2") &&
                scan.Controls.OfType<PictureBox>().Single().Image == null && !db.Modified,
                "next dense frame after miss reaches wizard, stops camera, clears guide, waits for page two");
            scan.Close();
        }
        using (var w = new Wizard(db))
        {
                w.Show();
                Application.DoEvents();
                Check(!w.CameraRunning && !w.ReadyToCommit, "dialog starts offline and disarmed");
                for (int i = 1; i <= 2; i++)
                {
                    using (var image = new Bitmap(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                                                               "Test-v2-" + i + "-von-2.png")))
                    using (var frame = new Bitmap(1280, 720, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                    using (var g = Graphics.FromImage(frame))
                    using (var camera = new Camera())
                    {
                        g.Clear(Color.Gray);
                        g.DrawImage(image, 390, 40, 504, 594);
                        g.Flush();
                        Page received = null;
                        camera.Deliver = (sender, guide, page, error) => {
                            if (guide != null) guide.Dispose();
                            received = page;
                        };
                        typeof(Camera).GetMethod("Frame", BindingFlags.NonPublic | BindingFlags.Instance)
                            .Invoke(camera, new object[] { null, new AForge.Video.NewFrameEventArgs(frame) });
                        Check(received != null && received.Index == i - 1 && received.Version == 2,
                              "camera callback with synthetic v2 frame " + i);
                        w.Received(received);
                        Application.DoEvents();
                        Check(!w.ReadyToCommit && !w.Applied && w.PreviewCount == (i == 1 ? 0 : 2),
                              "v2 demo page " + i + " stays read-only and waits for full set");
                    }
                }
                Application.DoEvents();
                Check(w.PreviewCount == 2 && w.ProposedCount == 1 && !w.ReadyToCommit,
                      "preview: one safe suggestion, no automatic write");
                var apply = w.Controls.OfType<Button>().Single(b => b.Name == "review");
                Check(!apply.Enabled && apply.BackColor != Color.FromArgb(0, 102, 100),
                      "disabled import is visually inactive");
                w.Close();
                Application.DoEvents();
                Check(!Vault.HasOtp(e), "cancel leaves original entry untouched");
        }
        db.Close();
        File.Delete(dialogFixture);
    }
    static void CheckSelection()
    {
        var dir = Path.Combine(Path.GetTempPath(), "BridgeSelect-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "Beispiel.kdbx");
        var io = IOConnectionInfo.FromPath(file);
        var k = new CompositeKey();
        k.AddUserKey(new KcpPassword("Only-public-test-fixtures"));
        var db = new PwDatabase();
        db.New(io, k);
        db.RootGroup.Name = "Privat";
        foreach (string provider in new[] { "Orion", "Hafen" })
        {
            var entry = new PwEntry(true,true);
            entry.Strings.Set("Title", new ProtectedString(false, provider));
            entry.Strings.Set("UserName", new ProtectedString(false, "mail@example.invalid"));
            db.RootGroup.AddEntry(entry,true);
        }
        db.Save(null);
        var before = File.ReadAllBytes(file);
        string backup = null;
        foreach (string action in new[] { "reject", "stale", "approve" })
        using (var w = new Wizard(db))
        {
            w.Show(); Application.DoEvents();
            for (int i = 0; i < 2; i++)
            {
                var fixture = Fixture.Item(i == 0 ? "Orion" : "Hafen", "mail@example.invalid");
                using (var b = Fixture.Image(Fixture.Page(i, 2, 999, fixture))) w.Received(Decoder.Frame(b));
                Application.DoEvents();
                if (i == 0) Check(w.PreviewCount == 0 && !w.ReadyToCommit, "incomplete set cannot be approved");
            }
            var table = w.Controls.OfType<ListView>().Single();
            var buttons = w.Controls.OfType<Button>().Where(b=>b.Name != "").ToDictionary(b=>b.Name);
            Check(w.PreviewCount == 2 && w.ProposedCount == 2 && table.CheckedItems.Count == 0,
                  "two non-demo mappings, neither selected");
            table.Items[1].Checked = true;
            Application.DoEvents();
            Check(!buttons["confirm"].Visible && !buttons["confirm"].Enabled, "cannot confirm from scan view");
            buttons["review"].PerformClick(); Application.DoEvents();
            var summary = w.Controls.Find("summary",true).Single();
            Check(summary.Visible && summary.Text.Contains("Hafen") && !summary.Text.Contains("Orion") &&
                  !summary.Text.Contains("GEZDGNBV") && !w.Applied && !db.Modified && Directory.GetFiles(dir).Length==1,
                  "review exactly one checked target without keys, no disk writes");
            if (action == "reject")
            {
                buttons["back"].PerformClick(); Application.DoEvents();
                Check(!summary.Visible && table.CheckedItems.Count == 1 && !buttons["confirm"].Enabled,
                      "back keeps choices but disarms confirmation");
                buttons["review"].PerformClick(); Application.DoEvents();
                buttons["discard"].PerformClick(); Application.DoEvents();
                Check(!w.Applied && !db.Modified && Directory.GetFiles(dir).Length == 1 &&
                      before.SequenceEqual(File.ReadAllBytes(file)), "discard review: no write, no backup");
            }
            else if (action == "stale")
            {
                table.Items[0].Checked = true;
                buttons["confirm"].PerformClick(); Application.DoEvents();
                Check(!w.Applied && !db.Modified && Directory.GetFiles(dir).Length == 1,
                      "selection changed after review cannot commit");
                w.Close();
            }
            else
            {
                buttons["confirm"].PerformClick(); Application.DoEvents();
                backup = w.BackupPath;
                Check(w.Applied && db.Modified && before.SequenceEqual(File.ReadAllBytes(backup)) &&
                      before.SequenceEqual(File.ReadAllBytes(file)), "confirm only: verified backup, manual save pending");
            }
        }
        db.Save(null); db.Close(); db.Open(io,k,null);
        var entries = Vault.Entries(db);
        Check(entries.Count == 2 && !Vault.HasOtp(entries.Single(e=>e.Strings.ReadSafe("Title")=="Orion")) &&
              SameCode(entries.Single(e=>e.Strings.ReadSafe("Title")=="Hafen"), db, Fixture.Key, 6),
              "after KDBX reopen only the checked suggestion produces native OTP");
        db.Close(); db.Open(IOConnectionInfo.FromPath(backup),k,null);
        Check(!Vault.Entries(db).Any(Vault.HasOtp), "backup reopens without either OTP");
        db.Close(); File.Delete(file); File.Delete(backup); Directory.Delete(dir);
    }
    static void Check(bool ok, string name)
    {
        if (!ok)
            throw new Exception("FAIL: " + name);
        Console.WriteLine("OK  " + name);
        passed++;
    }
    static void Reject(Action op, string name)
    {
        try
        {
            op();
        }
        catch (Refusal)
        {
            Check(true, name);
            return;
        }
        Check(false, name);
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Bootstrap();
            Run(args);
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("TEST FAILED: " + e.GetType().Name + " / " + e.Message);
            return 1;
        }
    }
    static void Bootstrap()
    {
        string kp = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "KeePass.exe");
        using (var f = File.OpenRead(kp)) using (var sha = SHA256.Create())
        {
            if (BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "") !=
                "7CA115799A283DD437060D4EE9D91C1F413622FCF9E837E87DE57CE4809FE93F")
                throw new InvalidOperationException("Wrong KeePass version.");
            Assembly.LoadFrom(kp);
        }
        foreach (string lib in new[] { "AForge.dll", "AForge.Video.dll", "AForge.Video.DirectShow.dll",
                                       "zxing.dll", "OtpBridge.dll" })
            Assembly.LoadFrom(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, lib));
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Run(string[] args)
    {
        var locale = System.Threading.Thread.CurrentThread;
        locale.CurrentUICulture = new System.Globalization.CultureInfo("de-DE");
        if(args.Length==1 && args[0]=="updates") {Loader();UpdateTests();return;}
        if(args.Length==1 && args[0]=="loader") {Loader();return;}
        if(args.Length==1 && args[0]=="live") {LiveTests();Loader();return;}
        if(args.Length==1 && args[0]=="next") {NextTests();return;}
        var bridge = new OtpBridgeExt();
        locale.CurrentUICulture = new System.Globalization.CultureInfo("en-US");
        Check(bridge.GetMenuItem(PluginMenuType.Main).DropDownItems["import"].Text.ToLowerInvariant().Contains("import"), "English import menu");
        bool removable;
        try { Vault.Ready(null, out removable); throw new Exception("No vault accepted"); }
        catch(Refusal ex) { Check(ex.Message.Contains("save"), "English save warning"); }
        locale.CurrentUICulture = new System.Globalization.CultureInfo("de-DE");
        Check(bridge.GetMenuItem(PluginMenuType.Main).DropDownItems["import"].Text.Contains("importieren"), "German import menu");
        Check(bridge.GetMenuItem(PluginMenuType.Main).Text == "Bix KeePassOTP" &&
              bridge.GetMenuItem(PluginMenuType.Entry).Text == "Bix KeePassOTP", "Bix KeePassOTP menu identity");
        Check(((System.Reflection.AssemblyTitleAttribute)Attribute.GetCustomAttribute(typeof(OtpBridgeExt).Assembly,
              typeof(System.Reflection.AssemblyTitleAttribute))).Title == "Bix KeePassOTP", "plugin title matches menus");
        Check(typeof(OtpBridgeExt).Assembly.GetName().Version == new Version(2,1,2,0), "plugin release version");
        Check(Vault.Allowed(@"F:\", DriveType.Removable, true), "ready removable drive accepted without label or format");
        Check(Vault.Allowed(@"z:\", DriveType.Removable, true), "lowercase removable drive letter accepted");
        Check(Vault.Allowed(@"C:\", DriveType.Fixed, true), "existing fixed drive support");
        Check(Vault.Allowed(@"P:\", DriveType.Fixed, true), "a fixed disk may use any letter");
        Check(!Vault.Allowed(@"F:\", DriveType.Removable, false), "offline removable refused");
        Check(!Vault.Allowed(@"C:\", DriveType.Fixed, false), "offline fixed refused");
        foreach (var kind in new[] {DriveType.Network, DriveType.NoRootDirectory, DriveType.Unknown, DriveType.CDRom, DriveType.Ram})
            Check(!Vault.Allowed(@"Z:\", kind, true), "unsupported drive refused: " + kind);
        foreach (var root in new[] {null, "", "F:", @"1:\", @"F:\folder", @"\\server\share\", @"\\?\F:\"})
            Check(!Vault.Allowed(root, DriveType.Removable, true), "invalid or non-local drive root refused");
        foreach (var name in new[] {"Scanner-dicht.png", "Scanner-invertiert.png", "Scanner-HD.png"})
        using (var image = new Bitmap(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name)))
        {
            var read = Decoder.Frame(image);
            Check(read != null && read.Accounts.Count == 10 && read.Index == 0 && read.Total == 2 &&
                  read.Accounts[9].Issuer == "Demo Service 9" && read.Accounts[0].Name == "alex0@example.invalid",
                  "dense camera export: " + name);
        }
        const string one="otpauth://totp/Atlas%3Aalex%40example.invalid?issuer=Atlas&secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        using (var qr=Fixture.Image(one)) {
            var single=Decoder.Frame(qr);var a=single.Accounts.Single();
            Check(single.Total==1 && single.Index==0 && a.Issuer=="Atlas" && a.Name=="alex@example.invalid" && a.Key.IsProtected &&
                  a.Length==6 && a.Algorithm=="HMAC-SHA-1" && a.Key.ReadString()=="GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ",
                  "ordinary setup QR to protected TOTP with default parameters");
        }
        var sha=Decoder.Parse(one+"&algorithm=SHA256&digits=8&period=30").Accounts.Single();
        Check(sha.Algorithm=="HMAC-SHA-256" && sha.Length==8,"setup QR SHA256 / eight digits");
        Check(Decoder.Parse(one+"&period=60&digits=7").Accounts.Single().Length==7 && Decoder.Parse(one+"&period=60").Accounts.Single().Period==60,"custom period and 7 digits accepted");
        foreach(var bad in new[]{one+"&period=4",one+"&period=301",one+"&period=+30",one+"&period=30&period=30",one+"&secret=ABC",one+"&counter=0",one+"&digits=9",one+"&algorithm=MD5",
            one.Replace("totp/","hotp/"),one.Replace("issuer=Atlas","issuer=wrong"),one.Replace("GEZD","0EZD"),
            one.Replace("alex","%7BPASSWORD%7D"),one.Replace("alex","%0A"),one.Replace("alex","%ZZ"),one+"#ignored"})
            Reject(()=>Decoder.Parse(bad),"invalid or unsupported setup parameters refused");
        Reject(()=>Picture.Load(@"\\example.invalid\share\pic.png"),"network image refused before open");
        var malformed=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".png");
        var badHeader=File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Scanner-dicht.png"));
        badHeader[18]=255; File.WriteAllBytes(malformed,badHeader);
        Reject(()=>Picture.Load(malformed),"oversized image refused before decode"); File.Delete(malformed);
        NextTests();
        InputTests();
        LegacyTests();
        BackupTests();
        MismatchTest();
        PictureTest();
        PickerTest();
        using (var image = Fixture.Image())
        {
            var page = Decoder.Frame(image);
            Check(page != null && page.Accounts.Count == 2 && page.Accounts[1].Name == "test" &&
                      page.Accounts[0].Issuer == "Atlas",
                  "camera image -> two correctly labelled accounts");
            Check(page.Accounts[0].Key.IsProtected &&
                      page.Accounts[0].Key.ReadString() == "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ",
                  "protected native Base32 value");
            Check(page.Accounts[1].Length == 8 && page.Accounts[1].Algorithm == "HMAC-SHA-256",
                  "algorithm and digits");
            using (var noCode = new Bitmap(480, 360))
                Check(Decoder.Frame(noCode) == null, "empty frame ignored");
        }
        Reject(() => Decoder.Parse("https://example.invalid/"), "unrelated QR");
        Reject(() => Decoder.Parse(Fixture.Url(new byte[] { 10, 200, 7 })), "truncated protobuf");
        Reject(() => Decoder.Parse(Fixture.Page(0, 1, 1, Fixture.Item("Lab", "alice", 1))),
               "counter based HOTP blocked");
        Reject(() => Decoder.Parse(Fixture.Page(0, 1, 1, Fixture.Item("Lab", "alice", 2, 4))),
               "unsupported algorithm blocked");
        Reject(() => Decoder.Parse(Fixture.Page(0, 1, 1, Fixture.Item("Lab", "{PASSWORD}"))),
               "active field placeholders rejected");
        using (var supplied =
                   new Bitmap(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Kamera-Test.png")))
        {
            var decoded = Decoder.Frame(supplied);
            Check(decoded != null && decoded.Accounts.Count == 2 && decoded.Accounts[0].Issuer == "Atlas" &&
                      decoded.Accounts[1].Issuer == "Nord",
                  "packaged camera test image decodes");
        }
        var pair = new Batch();
        for (int i = 1; i <= 2; i++)
        {
            using (var picture = new Bitmap(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                                                        "Bridge-Demo-" + i + "-von-2.png")))
            using (var reduced = new Bitmap(picture, 336, 396))
            {
                var fullPage = Decoder.Frame(picture);
                var smaller = Decoder.Frame(reduced);
                Check(fullPage != null && smaller != null && fullPage.Index == i - 1 &&
                      fullPage.Index == smaller.Index && fullPage.Accounts[0].Label == smaller.Accounts[0].Label,
                      "delivered demo QR page " + i + " original and reduced");
                pair.Add(smaller);
            }
        }
        Check(pair.Complete && pair.All.Count == 2 && pair.All[0].Issuer == "Atlas" &&
              pair.All[1].Issuer == "Nord", "delivered two-page set accepted");
        foreach (ulong version in new ulong[] { 1, 2 })
        {
            using (var bmp = Fixture.Image(Fixture.Extended(version, 0, 1, Fixture.UniqueId())))
            {
                var account = Decoder.Frame(bmp).Accounts.Single();
                Check(account.Name == "demo@example.invalid" && account.Issuer == "Atlas" &&
                      account.Key.ReadString() == "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ" &&
                      account.Length == 6 && account.Algorithm == "HMAC-SHA-1",
                      "optional uniqueId does not change account or OTP, version " + version);
            }
        }
        Reject(() => Decoder.Parse(Fixture.Extended(2, 0, 1, 66, 3, 5)), "truncated identifier rejected");
        Reject(() => Decoder.Parse(Fixture.Extended(2, 0, 1, 66, 1, 255)), "invalid UTF-8 identifier rejected");
        Reject(() => Decoder.Parse(Fixture.Extended(2, 0, 1, 66, 0, 66, 0)), "duplicate identifier rejected");
        Reject(() => Decoder.Parse(Fixture.Extended(2, 0, 1, 64, 0)), "wrong identifier wire type rejected");
        Reject(() => Decoder.Parse(Fixture.Extended(2, 0, 1, 74, 0)), "unknown account field still blocked");
        try
        {
            Decoder.Parse(Fixture.Extended(2, 0, 1, 74, 0));
            Check(false, "unexpected accept");
        }
        catch (Refusal ex)
        {
            Check(ex.Message == "Unbekanntes Kontofeld (K9/2). Keine Übernahme.",
                  "unsupported field reports schema tag only");
        }
        Reject(() => Decoder.Parse(Fixture.Extended(3, 0, 1)), "unsupported version still blocked");
        var versions = new Batch();
        versions.Add(Decoder.Parse(Fixture.Extended(1, 0, 2)));
        Reject(() => versions.Add(Decoder.Parse(Fixture.Extended(2, 1, 2))), "mixed version batch blocked");
        Check(!versions.Complete, "mixed version batch remains incomplete");
        var large = new Batch();
        foreach (int i in new[] { 1, 0 })
        {
            var samples = Enumerable.Range(i * 10, i == 0 ? 10 : 9)
                              .Select(x => Fixture.Item("Demo" + x, "account" + x + "@example.invalid"))
                              .ToArray();
            using (var bitmap = Fixture.Image(Fixture.Page(i, 2, 1729, samples)))
                large.Add(Decoder.Frame(bitmap));
        }
        Check(large.Complete && large.All.Count == 19 &&
                  large.All.Select(x => x.Issuer)
                      .SequenceEqual(Enumerable.Range(0, 19).Select(x => "Demo" + x)),
              "19 synthetic accounts from two QR images in reverse order");
        var scan = new Batch();
        var first = Decoder.Parse(Fixture.Page(0, 2, 9, Fixture.Item("Atlas", "demo")));
        scan.Add(first);
        Check(!scan.Complete, "missing pages block import");
        Check(!scan.Add(first), "duplicate scan idempotent");
        Reject(() => scan.Add(Decoder.Parse(Fixture.Page(1, 2, 8, Fixture.Item("Nord", "two")))),
               "mixed export blocked");
        scan.Add(Decoder.Parse(Fixture.Page(1, 2, 9, Fixture.Item("Nord", "two"))));
        Check(scan.Complete && scan.All.Count == 2, "complete multi-page batch");
        var dir = Path.Combine(Path.GetTempPath(), "OtpBridgeDemo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "Example.kdbx");
        var io = IOConnectionInfo.FromPath(file);
        var k = new CompositeKey();
        k.AddUserKey(new KcpPassword("Demo-only-not-for-use"));
        var db = new PwDatabase();
        db.New(io, k);
        var atlas = new PwEntry(true, true);
        atlas.Strings.Set("Title", new ProtectedString(false, "Atlas - Privat"));
        atlas.Strings.Set("URL", new ProtectedString(false, "https://atlas.invalid/"));
        atlas.Strings.Set("UserName", new ProtectedString(false, "demo@example.invalid"));
        atlas.Strings.Set("Password", new ProtectedString(true, "fixture"));
        atlas.Strings.Set("Notes", new ProtectedString(false, "hello"));
        db.RootGroup.AddEntry(atlas, true);
        var second = new PwEntry(true, true);
        second.Strings.Set("Title", new ProtectedString(false, "Nord"));
        second.Strings.Set("UserName", new ProtectedString(false, "test"));
        second.Strings.Set("otp", new ProtectedString(true, "already-present"));
        db.RootGroup.AddEntry(second, true);
        var trash = new PwGroup(true, true, "Bin", PwIcon.TrashBin);
        db.RootGroup.AddGroup(trash, true);
        db.RecycleBinUuid = trash.Uuid;
        trash.AddEntry(new PwEntry(true, true), true);
        db.Save(null);
        var original = File.ReadAllBytes(file);
        var isolatedLocal = Path.Combine(dir, "LocalAppData");
        Directory.CreateDirectory(isolatedLocal);
        string copy;
        using (var stream = File.OpenRead(file))
        {
            copy = Vault.Snapshot(file, stream, db.HashOfFileOnDisk, isolatedLocal, true);
            Check(Path.GetDirectoryName(copy) == Path.Combine(isolatedLocal, "OtpBridge", "Backups"),
                  "mounted snapshot goes to local app data, not the source folder");
            Check(Path.GetFileName(copy).StartsWith("Removable.vor-OTP-", StringComparison.Ordinal), "generic removable backup name");
            Check(!Path.GetFileName(copy).Contains("Example") && File.ReadAllBytes(copy).SequenceEqual(original),
                  "opaque encrypted backup verified byte for byte");
            var copyDb = new PwDatabase();
            copyDb.Open(IOConnectionInfo.FromPath(copy), k, null);
            Check(copyDb.RootGroup.FindEntry(atlas.Uuid,true) != null && !Vault.HasOtp(copyDb.RootGroup.FindEntry(atlas.Uuid,true)),
                  "isolated mounted snapshot reopens as original");
            copyDb.Close();
            Reject(() => Vault.Snapshot(file,stream,new byte[32],isolatedLocal, true),
                   "mounted source conflict refuses new snapshot");
            Reject(() => Vault.Snapshot(file,stream,db.HashOfFileOnDisk,"", true),
                   "mounted drive missing local backup location cannot fall back to source");
            Check(Directory.GetFiles(Path.GetDirectoryName(copy)).Length == 1 && !db.Modified,
                  "refusals never stage an edit or create further backups");
        }
        File.Delete(copy);
        Directory.Delete(Path.GetDirectoryName(copy));
        Directory.Delete(Path.Combine(isolatedLocal,"OtpBridge"));
        Directory.Delete(isolatedLocal);
        var demo = Decoder.Parse(Fixture.Example()).Accounts;
        var entries = Vault.Entries(db);
        Check(entries.Count == 2, "recycle bin excluded");
        var index = new Inventory(entries);
        Check(FindingRow.Compare(index,demo[0],entries,null,false).Plan.Entry == atlas, "domain + username match");
        Check(FindingRow.Compare(index,demo[0],new List<PwEntry> { atlas, atlas.CloneDeep() },null,false).Plan.Entry == null,
              "ambiguous match not preselected");
        Check(FindingRow.Compare(index,demo[1],entries,null,false).Plan.Entry == null && Vault.HasOtp(second),
              "existing third-party OTP protected");
        using (var w = new Wizard(db))
        {
            w.Show();
            Application.DoEvents();
            using (var b = Fixture.Image()) w.Received(Decoder.Frame(b));
            Application.DoEvents();
            var table = w.Controls.OfType<ListView>().Single();
            Check(table.Columns.Count >= 5 && table.Items[0].SubItems[2].Text == "Atlas - Privat" &&
                  table.Items[0].SubItems[3].Text == "demo@example.invalid" &&
                  table.Items[0].SubItems[1].Text == "Vorschlag" && !table.Items[0].UseItemStyleForSubItems &&
                  table.Items[0].SubItems[1].BackColor != Color.White,
                  "distinct prefilled suggestion, readable title and login without manual selection");

            Check(table.CheckBoxes && table.CheckedItems.Count == 0 && !w.ReadyToCommit,
                  "no proposed mapping is checked by default");
            table.Items[0].Checked = true;
            Application.DoEvents();
            Check(w.ReadyToCommit && !db.Modified, "checking only enables review");
            table.SelectedIndices.Clear();
            table.Items[1].Selected = true;
            Application.DoEvents();
            table.Items[1].Checked = true;
            Application.DoEvents();
            Check(!w.ReadyToCommit, "missing checked target blocks action");
            Press(w,"editTarget"); var matches=Find<ListView>(w,"matches");
            matches.Items[0].Selected=true; Application.DoEvents(); Press(w,"useTarget");
            Application.DoEvents();
            Check(!table.Items[1].Checked && w.ReadyToCommit, "a target change disarms only its own row");
            table.Items[1].Checked = true;
            Application.DoEvents();
            Check(!w.ReadyToCommit, "duplicate checked target blocks review");
            Press(w,"editTarget"); Press(w,"newTarget");
            Application.DoEvents();
            Check(!table.Items[1].Checked && w.ReadyToCommit && w.ProposedCount == 2,
                  "new entry selection needs fresh approval");
            w.Close();
            Application.DoEvents();
            Check(!db.Modified, "production dialog cancellation is a no-op");
        }
        var p = new Choice(demo[0], atlas, false);
        Reject(() => Vault.Apply(db, new[] { p }, true), "changed drive type invalidates the reviewed backup destination");
        Check(!db.Modified && !Vault.HasOtp(atlas), "drive type conflict leaves the database unchanged");
        Reject(() => Vault.Apply(db, new[] { p, new Choice(demo[1], second, false) }, false),
               "existing OTP blocks whole batch");
        Reject(() => Vault.Apply(db, new[] { p, new Choice(demo[1], atlas, false) }, false),
               "two accounts cannot target one entry");
        Check(!db.Modified && !Vault.HasOtp(atlas), "no partial update on conflict");
        db.Modified = true;
        Reject(() => Vault.Apply(db, new[] { p }, false), "dirty DB blocked");
        db.Modified = false;
        using (var a = File.Open(file, FileMode.Append)) a.WriteByte(1);
        Reject(() => Vault.Apply(db, new[] { p }, false), "disk change blocks import");
        File.WriteAllBytes(file, original);
        string backup = Vault.Apply(db, new[] { p, new Choice(demo[1], null, true) }, false);
        Check(db.Modified && File.ReadAllBytes(file).SequenceEqual(original),
              "staged only, main file untouched");
        Check(backup != file && File.ReadAllBytes(backup).SequenceEqual(original),
              "byte-identical encrypted backup");
        db.Save(null);
        db.Close();
        db.Open(io, k, null);
        var reread = db.RootGroup.FindEntry(atlas.Uuid, true);
        var strings = reread.Strings;
        Check(strings.ReadSafe("Notes") == "hello" && strings.ReadSafe("Password") == "fixture" &&
                  strings.GetSafe("TimeOtp-Secret-Base32").IsProtected &&
                  strings.ReadSafe("TimeOtp-Secret-Base32") == demo[0].Key.ReadString(),
              "KDBX reopen: native fields, UUID, password and notes preserved");
        Check(reread.History.UCount == 1 && !Vault.HasOtp(reread.History.GetAt(0)),
              "pre-import history intact");
        var added = Vault.Entries(db).Single(x => x.Strings.ReadSafe("TimeOtp-Length") == "8");
        Check(added.Strings.ReadSafe("Title") == "Nord" && added.Strings.ReadSafe("Password") == "",
              "new only by explicit selection");
        Check(SprEngine.Compile("{TIMEOTP}", new SprContext(reread, db, SprCompileFlags.All)).Length == 6 &&
                  SprEngine.Compile("{TIMEOTP}", new SprContext(added, db, SprCompileFlags.All)).Length == 8,
              "KeePass native TIMEOTP after reload");
        Check(SameCode(reread, db, Fixture.Key, 6) &&
                  SameCode(added, db, System.Text.Encoding.ASCII.GetBytes("Another demo key 123"), 8),
              "both native OTPs agree with independent .NET HMAC reference");
        db.Close();
        db.Open(IOConnectionInfo.FromPath(backup), k, null);
        Check(!Vault.HasOtp(db.RootGroup.FindEntry(atlas.Uuid, true)) && Vault.Entries(db).Count == 2,
              "backup reopens as original");
        db.Close();
        File.Delete(backup);
        File.Delete(file);
        Directory.Delete(dir);
        var plugin = new OtpBridgeExt();
        Check(plugin.GetMenuItem(KeePass.Plugins.PluginMenuType.Main) != null &&
                  plugin.GetMenuItem(KeePass.Plugins.PluginMenuType.Tray) == null,
              "KeePass menu integration");
        Check(System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(OtpBridgeExt).Assembly.Location)
                      .ProductName == "KeePass Plugin",
              "loader product name");
        TestDialog();
        CheckSelection();
        LiveTests();
        Loader();
        UpdateTests();
        // No real records are used by this runner.
        Console.WriteLine("Passed: " + passed);
    }
}