using System;
using System.Windows.Controls;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace WGSplit
{
    internal sealed partial class App
    {
        static void DisableStartup()
        {
            using (var run = Registry.CurrentUser.OpenSubKey(Run, true))
                if (run != null) run.DeleteValue("WGSplit", false);
        }

        bool Enabled(string name)
        {
            bool enabled = view.Find<CheckBox>(name).IsChecked == true;
            return enabled;
        }

        void LoadSettings()
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Settings))
            using (var startup = Registry.CurrentUser.CreateSubKey(Run))
            {
                foreach (string id in new[] { "AutoStart", "Hidden", "Minimize", "CloseTray", "Notifications", "KeepDirectRoutes" })
                {
                    var box = view.Find<CheckBox>(id);
                    box.IsChecked = id == "AutoStart" ? startup.GetValue("WGSplit") != null :
                        (int)key.GetValue(id, id == "Hidden" || id == "KeepDirectRoutes" ? 0 : 1) != 0;
                    box.Click += delegate {
                        try
                        {
                            if (id == "AutoStart")
                            {
                                using (var run = Registry.CurrentUser.CreateSubKey(Run))
                                {
                                    if (Enabled(id)) run.SetValue("WGSplit", "\"" + Forms.Application.ExecutablePath + "\" --login");
                                    else run.DeleteValue("WGSplit", false);
                                }
                            }
                            else using (var prefs = Registry.CurrentUser.CreateSubKey(Settings))
                                prefs.SetValue(id, Enabled(id) ? 1 : 0);
                            if (id == "KeepDirectRoutes" && !Enabled(id) && !state.Active)
                                Refresh("clear-routes");
                        }
                        catch { box.IsChecked = !box.IsChecked; Alert("Windows could not save this setting."); }
                    };
                }
            }
        }
    }
}
