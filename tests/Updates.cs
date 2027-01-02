// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using KeePass.Forms;
using KeePass.Plugins;
using KeePass.Util;
using KeePassLib.Serialization;
using OtpBridge;

partial class Tests
{
    const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;

    // Exercise the pinned KeePass 2.61 pipeline without Run, scheduling or downloads.
    static void CheckRow(string url, byte[] data, UpdateComponentStatus status, string available)
    {
        var check = typeof(UpdateCheckEx);
        var installed = (List<UpdateComponentInfo>)check.GetMethod("GetInstalledComponents", PrivateStatic)
            .Invoke(null, null);
        var plugin = installed.Single(c => c.Name == "Bix KeePassOTP");
        var urls = (List<string>)check.GetMethod("GetUrls", PrivateStatic).Invoke(null, new object[] { installed });
        Check(plugin.UpdateUrl == url && urls.Count == (url.Length == 0 ? 1 : 2) &&
              (url.Length == 0 || urls.Contains(url)), "only opted-in checks include the plugin URL");
        var feeds = new Dictionary<string, List<UpdateComponentInfo>>();
        if (data != null)
            feeds[url.ToLower()] = (List<UpdateComponentInfo>)check.GetMethod("LoadInfoFilePriv", PrivateStatic)
                .Invoke(null, new object[] { data, IOConnectionInfo.FromPath(url) });
        check.GetMethod("MergeInfo", PrivateStatic).Invoke(null, new object[] { installed, feeds });
        using (var form = new UpdateCheckForm())
        {
            form.InitEx(installed, false);
            form.Show();
            var row = Find<ListView>(form, "m_lvInfo").Items.Cast<ListViewItem>().Single(i => i.Text == plugin.Name);
            var cells = row.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(c => c.Text).ToArray();
            Console.WriteLine("KeePass 2.61: " + string.Join(" | ", cells));
            Check(cells[2] == "2.1.2" && cells[3] == available && plugin.Status == status, "native status: " + status);
            form.Close();
        }
    }

    static ToolStripMenuItem UpdateMenu(Plugin plugin)
    {
        var main = plugin.GetMenuItem(PluginMenuType.Main);
        var settings = (ToolStripMenuItem)main.DropDownItems["settings"];
        var updates = (ToolStripMenuItem)settings.DropDownItems["pluginUpdates"];
        Check(updates != null && updates.Text.Contains("GitHub"), "settings identify the update service");
        Check(updates.DropDownItems.Cast<ToolStripItem>().Any(item => !item.Enabled &&
              item.Text.Contains("IP") && item.Text.Contains("auto")), "notice covers IP and automatic checks");
        return updates;
    }

    static void UpdateTests()
    {
        // The real component collector enumerates Program.MainForm.PluginManager.
        var main = typeof(KeePass.Program).GetField("g_formMain", PrivateStatic);
        var previous = main.GetValue(null);
        var thread = System.Threading.Thread.CurrentThread;
        var culture = thread.CurrentUICulture;
        using (var window = new MainForm())
        {
            var dummy = new DummyHost { Window = window };
            var manager = typeof(MainForm).GetProperty("PluginManager", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(window, null);
            var type = manager.GetType();
            type.GetMethod("Initialize").Invoke(manager, new object[] { dummy.GetTransparentProxy() });
            main.SetValue(null, window);
            try
            {
                const string url = "https://raw.githubusercontent.com/BixHub/Bix-KeePassOTP/main/version.txt";
                Func<Plugin> load = delegate {
                    type.GetMethod("LoadPlugin").Invoke(manager,
                        new object[] { typeof(OtpBridgeExt).Assembly.Location, null, null, false });
                    var info = ((System.Collections.IEnumerable)manager).Cast<object>().Single();
                    return (Plugin)info.GetType().GetProperty("Interface").GetValue(info, null);
                };
                thread.CurrentUICulture = new System.Globalization.CultureInfo("de-DE");
                var plugin = load();
                CheckRow("", null, UpdateComponentStatus.Unknown, "?");
                var menu = UpdateMenu(plugin);
                var off = (ToolStripMenuItem)menu.DropDownItems["updatesOff"];
                var allow = (ToolStripMenuItem)menu.DropDownItems["updatesAllow"];
                Check(off.Checked && !allow.Checked && off.Text == "Aus", "no consent by default (German)");
                allow.PerformClick();
                Check(!off.Checked && allow.Checked && plugin.UpdateUrl == url, "explicit opt-in");
                CheckRow(url, null, UpdateComponentStatus.DownloadFailed, "?");
                CheckRow(url, Encoding.UTF8.GetBytes(":\nKeePassOtpBridge:2.1.3\n:\n"), UpdateComponentStatus.Unknown, "?");
                CheckRow(url, Encoding.UTF8.GetBytes(":\nBix KeePassOTP:2.1.3\n:\n"), UpdateComponentStatus.NewVerAvailable, "2.1.3");
                CheckRow(url, Encoding.UTF8.GetBytes(":\nBix KeePassOTP:2.1.1\n:\n"), UpdateComponentStatus.PreRelease, "2.1.1");
                CheckRow(url, Encoding.UTF8.GetBytes(":\nBix KeePassOTP:2.1.2\n:\n"), UpdateComponentStatus.UpToDate, "2.1.2");
                // The public feed advances only after the stable release is available.
                var feed = File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "version.txt"));
                var text = Encoding.UTF8.GetString(feed);
                bool published = text == ":\nBix KeePassOTP:2.1.2\n:\n";
                Check(published || text == ":\nBix KeePassOTP:2.1.1\n:\n", "exact release feed, UTF-8 without BOM");
                CheckRow(url, feed, published ? UpdateComponentStatus.UpToDate : UpdateComponentStatus.PreRelease,
                         published ? "2.1.2" : "2.1.1");
                type.GetMethod("UnloadAllPlugins").Invoke(manager, null);
                Check(string.IsNullOrEmpty(plugin.UpdateUrl), "no URL after termination");
                thread.CurrentUICulture = new System.Globalization.CultureInfo("en-US");
                plugin = load();
                menu = UpdateMenu(plugin);
                Check(menu.DropDownItems["updatesOff"].Text == "Off", "English update settings");
                Check(((ToolStripMenuItem)menu.DropDownItems["updatesAllow"]).Checked && plugin.UpdateUrl == url,
                      "opt-in restored from the same synthetic KeePass configuration");
                menu.DropDownItems["updatesOff"].PerformClick();
                CheckRow("", null, UpdateComponentStatus.Unknown, "?");
                type.GetMethod("UnloadAllPlugins").Invoke(manager, null);
                Check(string.IsNullOrEmpty(load().UpdateUrl), "opt-out persists across reload");
            }
            finally
            {
                thread.CurrentUICulture = culture;
                main.SetValue(null, previous);
                type.GetMethod("UnloadAllPlugins").Invoke(manager, null);
            }
        }
    }
}
