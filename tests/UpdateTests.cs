using System;
using System.IO;
using System.Text;

namespace WGSplit
{
    internal static partial class Tests
    {
        static void UpdateTests()
        {
            DateTime now = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            Assert(App.UntilNextCheck(DateTime.MinValue, now) == TimeSpan.Zero, "Initial check");
            Assert(App.UntilNextCheck(now, now.AddHours(71)) == TimeSpan.FromHours(1), "72 hour schedule");
            Assert(App.UntilNextCheck(now, now.AddDays(3)) == TimeSpan.Zero, "Check after three days");
            Assert(App.UntilNextCheck(now.AddDays(1), now) == TimeSpan.Zero, "Clock correction");
            Assert(!ReleaseClient.Trusted(new Uri("http://github.com/x")) &&
                !ReleaseClient.Trusted(new Uri("https://github.com.example.com/x")) &&
                !ReleaseClient.Trusted(new Uri("https://github.com:444/x")) &&
                ReleaseClient.Trusted(new Uri("https://release-assets.githubusercontent.com/x")), "HTTPS download hosts");

            const string sample = "{\"tag_name\":\"v0.10.1\",\"prerelease\":false,\"draft\":false,\"assets\":[" +
                "{\"name\":\"WGSplit-v0.10.1-x64.msi\",\"id\":1,\"state\":\"uploaded\",\"size\":3," +
                "\"digest\":\"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad\"}]}";
            var release = ReleaseClient.Parse(Encoding.UTF8.GetBytes(sample));
            Assert(release.Version > new Version(0, 9, 9, 0), "Numeric version comparison");
            Assert(App.InstallPrompt(release.Version, true).Contains("Disconnect the VPN") &&
                !App.InstallPrompt(release.Version, false).Contains("Disconnect"), "VPN-aware install confirmation");
            var active = new Status { State = "on", Id = "profile" };
            int calls = 0;
            var stopped = App.PrepareInstall(active, request => {
                calls++;
                if (calls == 1)
                {
                    Assert(request.Command == "status", "Check VPN before disconnect");
                    return active;
                }
                Assert(request.Command == "disconnect" && request.ExpectedId == active.Id, "Disconnect confirmed profile");
                var off = new Status();
                return off;
            });
            Assert(calls == 2 && !stopped.Active, "Install after successful disconnect");
            foreach (var before in new[] { new Status(), new Status { State = "on", Id = "other" } })
            {
                var changed = App.PrepareInstall(before, request => {
                    Assert(request.Command == "status", "Never disconnect an unconfirmed profile");
                    return active;
                });
                Assert(changed.Active, "Block install when VPN changed");
            }
            Assert(release.SamePackage(ReleaseClient.Parse(Encoding.UTF8.GetBytes(sample))), "Same installer");
            foreach (var invalid in new[] { sample.Replace("false", "true"), sample.Replace("0.10.1", "0.10.1-pre"),
                sample.Replace("x64", "arm64"), sample.Replace("sha256:", ""), sample.Replace("size\":3", "size\":999999999") })
            {
                try { ReleaseClient.Parse(Encoding.UTF8.GetBytes(invalid)); throw new Exception("Invalid release accepted."); }
                catch (InvalidDataException) { count++; }
            }
            using (var stream = new MemoryStream(Encoding.ASCII.GetBytes("abc"))) release.Verify(stream);
            foreach (var wrong in new[] { "abd", "ab" })
            {
                try
                {
                    using (var stream = new MemoryStream(Encoding.ASCII.GetBytes(wrong))) release.Verify(stream);
                    throw new Exception("Invalid installer accepted.");
                }
                catch (InvalidDataException) { count++; }
            }
        }

        static void ProbeRelease()
        {
            var latest = System.Threading.Tasks.Task.Run(() => ReleaseClient.Latest()).GetAwaiter().GetResult();
            Console.WriteLine("GitHub latest stable: " + latest.Name);
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "probe-" + Guid.NewGuid().ToString("N"));
            string path = latest.DownloadAsync(folder).GetAwaiter().GetResult();
            Console.WriteLine("Verified " + new FileInfo(path).Length + " bytes. Installer not launched.");
        }
    }
}
