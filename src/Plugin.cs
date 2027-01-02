// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using KeePassLib;
using KeePass.App;
using KeePass.Util;
using System.Windows.Forms;
using KeePass.Plugins;
using KeePass.UI;
[assembly:System.Reflection.AssemblyProduct("KeePass Plugin")]
[assembly:System.Reflection.AssemblyDescription("Offline TOTP migration, 2FA column and enrollment QR for KeePass 2")]
[assembly:System.Reflection.AssemblyCompany("BixHub")]
namespace OtpBridge
{
public sealed class OtpBridgeExt : Plugin
{
    IPluginHost host;
    CodeColumn column;
    ListView list;
    Timer timer;
    const string MaskKey = "OtpBridge.MaskCodes";
    internal const string SmartKey = "OtpBridge.SmartCopy";
    const string UpdateKey = "OtpBridge.AllowGitHubUpdateChecks";
    // KeePass may query this on a worker thread. Never access the UI or config there.
    volatile bool allowUpdates;
    public override string UpdateUrl
    {
        get { return allowUpdates ? "https://raw.githubusercontent.com/BixHub/Bix-KeePassOTP/main/version.txt" : null; }
    }
    internal bool smartCopy;
    bool masked, cleared;
    long last = -1;
    public override bool Initialize(IPluginHost h)
    {
        if (h == null || host != null)
            return false;
        host = h;
        try
        {
            masked = h.CustomConfig.GetBool(MaskKey, false);
            smartCopy = h.CustomConfig.GetBool(SmartKey, false);
            column = new CodeColumn(Copy);
            h.ColumnProviderPool.Add(column);
            list = h.MainWindow.Controls.Find("m_lvEntries", true).OfType<ListView>().FirstOrDefault();
            timer = new Timer { Interval = 200 };
            timer.Tick += Tick;
            timer.Start();
            allowUpdates = h.CustomConfig.GetBool(UpdateKey, false);
            return true;
        }
        catch (Exception)
        {
            Terminate();
            return false;
        }
    }
    void Tick(object sender, EventArgs args)
    {
        if (host == null || list == null || list.IsDisposed || !list.IsHandleCreated)
            return;
        long t = Live.Now;
        if (t == last)
            return;
        last = t;
        try
        {
            var layout = KeePass.Program.Config.MainWindow.EntryListColumns;
            var c = layout.FirstOrDefault(x => x.Type == KeePass.App.Configuration.AceColumnType.PluginExt &&
                                               x.CustomName == "2FA");
            if (c == null)
                return;
            bool hide = masked || c.HideWithAsterisks || !AppPolicy.Current.UnhidePasswords;
            if (hide && cleared)
                return;
            if (!hide && (!list.Visible || host.MainWindow.WindowState == FormWindowState.Minimized))
                return;
            CodeColumn.Refresh(list, layout, host.Database, hide);
            cleared = hide;
        }
        catch (Exception)
        { /* List is being recreated, retry next tick without logging data. */
        }
    }
    public override void Terminate()
    {
        allowUpdates = false;
        if (timer != null)
        {
            timer.Stop();
            timer.Tick -= Tick;
            timer.Dispose();
            timer = null;
        }
        if (host != null && column != null)
        {
            try
            {
                CodeColumn.Refresh(list, KeePass.Program.Config.MainWindow.EntryListColumns, null, true);
            }
            catch (Exception)
            {
            }
            host.ColumnProviderPool.Remove(column);
        }
        column = null;
        list = null;
        host = null;
    }
    PwEntry Selected()
    {
        if (host == null || host.MainWindow.IsDisposed || host.MainWindow.GetSelectedEntriesCount() != 1)
            return null;
        var e = host.MainWindow.GetSelectedEntry(true);
        return Live.Belongs(host.Database, e) && Live.Supported(e) ? e : null;
    }
    void Copy(PwEntry e)
    {
        if (e == null || e != Selected() || !AppPolicy.Try(AppPolicyId.CopyToClipboard))
            return;
        try
        {
            var db = host.Database;
            var unchanged = Live.Unchanged(e);
            var root = db.RootGroup;
            bool smart = smartCopy, hide = masked, modified = db.Modified;
            int period = Live.Period(e);
            Func<bool> valid = () => host != null && host.Database == db && db.IsOpen && db.RootGroup == root &&
                                     db.Modified == modified && e == Selected() && unchanged() &&
                                     AppPolicy.Current.CopyToClipboard && smartCopy == smart && masked == hide &&
                                     host.CustomConfig.GetBool(SmartKey, false) == smart &&
                                     host.CustomConfig.GetBool(MaskKey, false) == hide;
            if (!valid())
                return;
            var now = DateTimeOffset.UtcNow;
            bool defer = smart && Live.ShouldWait(now, period);
            if (!defer)
            {
                long sampled;
                string code = Live.Code(db, e, out sampled);
                if (!valid())
                    return;
                now = DateTimeOffset.UtcNow;
                if (sampled / period != now.ToUnixTimeSeconds() / period)
                    return;
                defer = smart && Live.ShouldWait(now, period);
                if (!defer && Store(code, e, db))
                    return;
            }
            if (defer)
            {
                bool failed = false;
                using (var wait = new SmartCopy(now.ToUnixTimeSeconds(), period, valid, delegate(long boundary) {
                           long sampled;
                           string fresh = Live.Code(db, e, out sampled);
                           if (sampled == boundary && valid() && Live.Now == boundary)
                               failed = !Store(fresh, e, db);
                       }))
                {
                    GlobalWindowManager.AddWindow(wait, wait);
                    try
                    {
                        wait.ShowDialog(host.MainWindow);
                    }
                    finally
                    {
                        GlobalWindowManager.RemoveWindow(wait);
                    }
                }
                if (!failed)
                    return;
            }
        }
        catch (Exception)
        {
        }
        if (host != null)
            MessageBox.Show(host.MainWindow,
                            I18n.T("Kein Code kopiert. Bitte TOTP und Zwischenablage prüfen.",
                                   "No code copied. Check TOTP and the clipboard."),
                            Ui.ProductName);
    }
    bool Store(string code, PwEntry e, PwDatabase db)
    {
        if (code.Length == 0 || !ClipboardUtil.Copy(code, false, true, e, db, host.MainWindow.Handle))
            return false;
        host.MainWindow.StartClipboardCountdown();
        return true;
    }
    void View(bool setup)
    {
        var e = Selected();
        if (e == null || !AppPolicy.Try(AppPolicyId.UnhidePasswords) || (setup && !AppPolicy.Try(AppPolicyId.Export)))
            return;
        var db = host.Database;
        var unchanged = Live.Unchanged(e);
        bool pending = false;
        Func<bool> valid = () => host != null && db == host.Database && e == Selected() && unchanged();
        bool defer = smartCopy;
        using (var view = new Display(db, e, setup, valid, delegate {
                   if (defer)
                       pending = true;
                   else
                       Copy(e);
               }, setup ? 30 : 60))
        {
            view.CloseOnCopy = defer;
            GlobalWindowManager.AddWindow(view, view);
            try
            {
                view.ShowDialog(host.MainWindow);
            }
            finally
            {
                GlobalWindowManager.RemoveWindow(view);
            }
        }
        if (pending && valid() && smartCopy)
            Copy(e);
    }
    public override ToolStripMenuItem GetMenuItem(PluginMenuType t)
    {
        if (t != PluginMenuType.Entry && t != PluginMenuType.Main)
            return null;
        var menu = new ToolStripMenuItem(Ui.ProductName);
        var mask =
            new ToolStripMenuItem(I18n.T("Codes in der 2FA-Spalte verdecken",
                                         "Hide codes in the 2FA column")) { Name = "maskCodes", Checked = masked };
        mask.Click += delegate
        {
            if (host == null)
                return;
            masked = !masked;
            mask.Checked = masked;
            host.CustomConfig.SetBool(MaskKey, masked);
            last = -1;
            cleared = false;
            Tick(null, EventArgs.Empty);
        };
        menu.DropDownOpening += delegate
        {
            mask.Checked = masked;
        };
        if (t == PluginMenuType.Main)
        {
            menu.DropDownItems.Add(new ToolStripMenuItem(I18n.T("2FA importieren…", "Import 2FA…"), null,
                                                         delegate { Open(Flow.Import); }) { Name = "import" });
            menu.DropDownItems.Add(new ToolStripMenuItem(I18n.T("Übernahme prüfen…", "Verify migration…"), null,
                                                         delegate { Open(Flow.Verify); }) { Name = "verify" });
            menu.DropDownItems.Add(new ToolStripMenuItem(I18n.T("OTP-Bestand durchsuchen…", "Browse OTP inventory…"),
                                                         null, delegate { Open(Flow.Health); }) { Name = "health" });
            menu.DropDownItems.Add(new ToolStripMenuItem(I18n.T("Altformate migrieren…", "Migrate legacy fields…"),
                                                         null, delegate { Open(Flow.Migrate); }) { Name = "migrate" });
            menu.DropDownItems.Add(new ToolStripSeparator());
            var settings = new ToolStripMenuItem(I18n.T("Einstellungen", "Settings")) { Name = "settings" };
            settings.DropDownItems.Add(mask);
            var smart = new ToolStripMenuItem(
                I18n.T("Smart Copy · unter 5 s auf frischen Code warten",
                       "Smart Copy · wait for a fresh code below 5 s")) { Name = "smartCopy", Checked = smartCopy };
            smart.Click += delegate
            {
                if (host == null)
                    return;
                host.CustomConfig.SetBool(SmartKey, !smartCopy);
                smart.Checked = smartCopy = !smartCopy;
            };
            settings.DropDownItems.Add(smart);
            settings.DropDownItems.Add(UpdateSettings());
            menu.DropDownItems.Add(settings);
            return menu;
        }
        var copy = new ToolStripMenuItem(I18n.T("2FA-Code kopieren", "Copy 2FA code"), null,
                                         delegate { Copy(Selected()); }) { Name = "copyCode" };
        var show = new ToolStripMenuItem(I18n.T("2FA-Code anzeigen…", "Show 2FA code…"), null,
                                         delegate { View(false); }) { Name = "showCode" };
        var setup = new ToolStripMenuItem(I18n.T("Einrichtungs-QR-Code anzeigen…", "Show setup QR code…"), null,
                                          delegate { View(true); }) { Name = "showSetup" };
        var import = new ToolStripMenuItem(I18n.T("2FA einrichten", "Set up 2FA")) { Name = "importQr" };
        menu.DropDownItems.AddRange(new ToolStripItem[] { copy, show, setup, import, new ToolStripSeparator(), mask });
        PwEntry target = null;
        foreach (var name in new[] { "snip", "openImage", "manual", "camera" })
        {
            var source = name;
            var label = source == "snip"        ? I18n.T("Bildschirmbereich…", "Screen region…")
                        : source == "openImage" ? I18n.T("QR-Bild…", "QR image…")
                        : source == "manual"    ? I18n.T("Manuell…", "Manual…")
                                                : I18n.T("Kamera…", "Camera…");
            import.DropDownItems.Add(new ToolStripMenuItem(label, null, delegate {
                if (target != null && target == CurrentTarget())
                    Open(Flow.Import, target, source);
            }) { Name = source });
        }
        menu.DropDownOpening += delegate
        {
            target = CurrentTarget();
            bool available = Selected() != null;
            copy.Available = show.Available = setup.Available = available;
            copy.Enabled = available && AppPolicy.Current.CopyToClipboard;
            show.Enabled = available && AppPolicy.Current.UnhidePasswords;
            setup.Enabled = available && Live.RevealAllowed;
            import.Available = !available;
            import.Enabled = target != null;
        };
        return menu;
    }
    ToolStripMenuItem UpdateSettings()
    {
        var menu = new ToolStripMenuItem(I18n.T("Plugin-Updateprüfung (GitHub)", "Plugin update checks (GitHub)"))
            { Name = "pluginUpdates" };
        var off = new ToolStripMenuItem(I18n.T("Aus", "Off")) { Name = "updatesOff" };
        var allow = new ToolStripMenuItem(I18n.T("Abruf durch KeePass erlauben", "Allow KeePass to check"))
            { Name = "updatesAllow" };
        var notice = new ToolStripMenuItem(I18n.T("Auch bei automatischer Prüfung sieht GitHub deine IP-Adresse.",
                                                  "GitHub sees your IP address even on automatic checks."))
            { Enabled = false };
        menu.DropDownItems.AddRange(new ToolStripItem[] { off, allow, new ToolStripSeparator(), notice });
        Action refresh = delegate {
            off.Checked = !allowUpdates;
            allow.Checked = allowUpdates;
        };
        refresh();
        menu.DropDownOpening += delegate { refresh(); };
        Action<bool> set = enabled => {
            if (host == null)
                return;
            host.CustomConfig.SetBool(UpdateKey, enabled);
            allowUpdates = enabled;
            refresh();
        };
        off.Click += delegate { set(false); };
        allow.Click += delegate { set(true); };
        return menu;
    }
    PwEntry CurrentTarget()
    {
        if (host == null || host.MainWindow.IsDisposed || host.MainWindow.GetSelectedEntriesCount() != 1)
            return null;
        var e = host.MainWindow.GetSelectedEntry(true);
        return Live.Belongs(host.Database, e) && !Vault.HasOtp(e) ? e : null;
    }
    void Open(Flow mode, PwEntry target = null, string source = null)
    {
        if (host == null)
            return;
        var db = host.Database;
        string backup = null;
        PwEntry destination = null;
        try
        {
            if (db == null || !db.IsOpen)
                throw new Refusal(I18n.T("Bitte zuerst eine Datenbank öffnen.", "Open a database first."));
            bool removable = false;
            if (mode != Flow.Health)
                Vault.Ready(db, out removable);
            using (var wizard = new Wizard(db, removable, mode, target))
            {
                wizard.StillActive = () =>
                    host != null && host.Database == db && db.IsOpen && (target == null || target == CurrentTarget());
                if (source != null)
                    wizard.Shown += delegate
                    {
                        wizard.BeginInvoke((Action)delegate {
                            if (!wizard.IsDisposed && wizard.StillActive())
                                wizard.StartWith(source);
                        });
                    };
                GlobalWindowManager.AddWindow(wizard, wizard);
                try
                {
                    wizard.ShowDialog(host.MainWindow);
                    if (wizard.Applied)
                        backup = wizard.BackupPath;
                    destination = wizard.Destination;
                }
                finally
                {
                    GlobalWindowManager.RemoveWindow(wizard);
                }
            }
            if (host == null || host.Database != db || !db.IsOpen)
                return;
            if (destination != null && Live.Belongs(db, destination))
            {
                host.MainWindow.UpdateUI(false, null, true, destination.ParentGroup, true, null, false);
                var sel = new KeePassLib.Collections.PwObjectList<PwEntry>();
                sel.Add(destination);
                host.MainWindow.SelectEntries(sel, true, true);
                host.MainWindow.EnsureVisibleEntry(destination.Uuid);
            }
            if (backup != null)
            {
                host.MainWindow.UpdateUI(false, null, false, null, true, null, true);
                MessageBox.Show(host.MainWindow,
                                I18n.T("Auswahl übernommen. Jetzt mit Strg+S speichern.\n",
                                       "Selection applied. Press Ctrl+S to save now.\n") +
                                    I18n.T("Am Handy alle Konten behalten.\n\nSicherung: ",
                                           "Keep all accounts on your phone.\n\nBackup: ") +
                                    backup,
                                Ui.ProductName);
            }
        }
        catch (Refusal ex)
        {
            MessageBox.Show(host.MainWindow, ex.Message, Ui.ProductName);
        }
        catch (System.IO.IOException)
        {
            MessageBox.Show(host.MainWindow,
                            I18n.T("Laufwerk nicht lesbar. Bitte Verbindung und Dateistatus prüfen.",
                                   "Cannot read the drive. Check the connection and file status."),
                            Ui.ProductName);
        }
        catch (Exception)
        {
            MessageBox.Show(host.MainWindow,
                            I18n.T("Bitte Datenbankstatus und Plugin-Dateien prüfen. Keine automatische Speicherung.",
                                   "Check the database status and plugin files. Changes are not saved automatically."),
                            Ui.ProductName);
        }
    }
}
}