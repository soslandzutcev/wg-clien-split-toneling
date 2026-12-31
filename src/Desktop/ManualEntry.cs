using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace WGSplit
{
    internal sealed partial class App
    {
        const string Template = "[Interface]\r\nPrivateKey = \r\nAddress = \r\n# DNS = \r\n\r\n" +
            "[Peer]\r\nPublicKey = \r\n# PresharedKey = \r\nEndpoint = \r\nAllowedIPs = 0.0.0.0/0\r\n";

        internal static Profile ManualProfile(string name, string text)
        {
            name = name.Trim();
            if (name.Length == 0 || name.Length > 80 || name.Any(char.IsControl))
                throw new InvalidDataException("Enter a profile name of up to 80 characters.");
            var profile = Profile.Parse(text);
            profile.Id = Guid.NewGuid();
            profile.Name = name;
            return profile;
        }

        void SaveProfile(Profile p)
        {
            if (pending != null) throw new InvalidDataException("Wait for the current operation to finish.");
            if (profiles.Any(item => item.Config == p.Config))
                throw new InvalidDataException("This configuration is already saved.");
            string original = p.Name;
            int suffix = 2;
            while (profiles.Any(item => item.Name == p.Name)) p.Name = original + " (" + (suffix++) + ")";
            vault.Save(p);
            profiles.Add(p);
            view.ProfileAdded(p, state);
            Update();
            if (state.Active) Alert("Saved " + p.Name + ". Your current tunnel is unchanged. Select the new profile in the tray to switch.");
        }

        void OpenManual()
        {
            Show();
            view.ShowManual();
        }

        void BindManualEntry()
        {
            var name = view.Find<TextBox>("NewName");
            var config = view.Find<TextBox>("NewConfig");
            var error = view.Find<TextBlock>("Validation");
            view.Find<Button>("Manual").Click += delegate { OpenManual(); };
            view.Find<Button>("CancelProfile").Click += delegate { view.Navigate(false); };
            view.Find<Button>("Template").Click += delegate {
                if (config.Text.Length > 0 && MessageBox.Show(Screen, "Replace the current configuration with a blank template?",
                    "Insert template", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                config.Text = Template;
                config.Focus();
                config.CaretIndex = Template.IndexOf("PrivateKey = ", StringComparison.Ordinal) + "PrivateKey = ".Length;
                error.Text = "";
            };
            view.Find<Button>("SaveProfile").Click += delegate {
                try
                {
                    SaveProfile(ManualProfile(name.Text, config.Text));
                    view.Navigate(false);
                }
                catch (InvalidDataException ex) { error.Text = ex.Message; }
                catch { error.Text = "Could not save this encrypted profile."; }
            };
        }
    }
}
