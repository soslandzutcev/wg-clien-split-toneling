using System;
using System.IO;
using System.Runtime.InteropServices;

namespace WGSplit
{
    internal static class Ipv6Guard
    {
        const string Name = "WG Split - IPv6 [781EC610]";
        const string Group = "WG Split";
        const string Ranges = "::2-fe7f:ffff:ffff:ffff:ffff:ffff:ffff:ffff,fec0::/10";

        static dynamic Policy()
        {
            object obj = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true));
            return obj;
        }

        public static void Install()
        {
            dynamic policy = Policy();
            foreach (int profile in new[] { 1, 2, 4 })
                if ((policy.CurrentProfileTypes & profile) != 0 && !policy.FirewallEnabled[profile])
                    throw new IOException("Windows Firewall must be enabled.");
            dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule", true));
            rule.Name = Name;
            rule.Grouping = Group;
            rule.Direction = 2;
            rule.Action = 0;
            rule.Protocol = 256;
            rule.RemoteAddresses = Ranges;
            rule.Profiles = 7;
            rule.Enabled = true;
            policy.Rules.Add(rule);
            dynamic applied = policy.Rules.Item(Name);
            if (!applied.Enabled || applied.Action != 0 || applied.Direction != 2 || applied.Grouping != Group)
                throw new IOException("Windows Firewall did not accept the IPv6 rule.");
        }

        public static void Remove()
        {
            dynamic policy = Policy();
            dynamic rule;
            try { rule = policy.Rules.Item(Name); }
            catch (FileNotFoundException) { return; }
            catch (COMException e) { if ((uint)e.ErrorCode == 0x80070002) return; throw; }
            if (rule.Grouping != Group) throw new IOException("IPv6 rule name is already in use.");
            policy.Rules.Remove(Name);
        }
    }
}
