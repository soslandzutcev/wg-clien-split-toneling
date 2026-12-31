using System;
using System.Linq;
using System.Windows.Forms;

namespace WGSplit
{
    internal static partial class Tests
    {
        static void TrayTests(Profile profile)
        {
            var second = new Profile { Id = Guid.NewGuid(), Name = "Home", Addresses = "10.0.0.2/32" };
            var profiles = new[] { profile, second };
            var active = new Status { State = "on", Id = profile.Id.ToString("N") };
            Profile clicked = null;
            bool toggled = false, import = false, manual = false;
            using (var menu = new ContextMenuStrip())
            {
                App.FillMenu(menu, profiles, active, "Connected", profile, false, p => clicked = p,
                    () => toggled = true, delegate {}, delegate {}, delegate {}, delegate {}, delegate {});
                var items = menu.Items.OfType<ToolStripMenuItem>().ToArray();
                Assert(items[0].Text.Contains("Connected") && items[1].Text.Contains(profile.Addresses), "Tray status");
                Assert(items.Single(i => i.Checked).Text == profile.Name, "Active profile check");
                items.Single(i => i.Text == second.Name).PerformClick();
                Assert(clicked == second, "Switch profile action");
                items.Single(i => i.Text == "Disconnect").PerformClick();
                Assert(toggled, "Disconnect action");
                App.FillMenu(menu, profiles, new Status(), "Disconnected", second, false, p => clicked = p,
                    delegate {}, delegate {}, () => import = true, () => manual = true, delegate {}, delegate {});
                items = menu.Items.OfType<ToolStripMenuItem>().ToArray();
                Assert(!items.Any(i => i.Checked), "Disconnected tray");
                items.Single(i => i.Text == profile.Name).PerformClick();
                Assert(clicked == profile, "Tray profile action");
                items.Single(i => i.Text.StartsWith("Import")).PerformClick();
                Assert(import, "Tray import action");
                items.Single(i => i.Text.StartsWith("Add manually")).PerformClick();
                Assert(manual, "Tray manual entry");
            }
        }
    }
}
