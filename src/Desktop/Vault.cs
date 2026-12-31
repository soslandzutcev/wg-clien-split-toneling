using System;
using System.IO;
using System.Security.Cryptography;

namespace WGSplit
{
    internal sealed class Vault
    {
        readonly string folder;
        public Vault(string path) { folder = path; }
        public string PathFor(Guid id)
        {
            string file = Path.Combine(folder, id.ToString("N") + ".profile");
            return file;
        }
        public void Save(Profile p)
        {
            Store(p, false);
        }
        public void Update(Profile p) { Store(p, true); }
        void Store(Profile p, bool replace)
        {
            Directory.CreateDirectory(folder);
            byte[] plain = Profile.Utf8.GetBytes(p.Name + "\n" + p.Config + (p.Direct == null ? "" : "\0" + p.Direct));
            try
            {
                byte[] cipher = ProtectedData.Protect(plain, p.Id.ToByteArray(), DataProtectionScope.CurrentUser);
                string destination = PathFor(p.Id);
                string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                        file.Write(cipher, 0, cipher.Length);
                    if (replace) File.Replace(temp, destination, null);
                    else File.Move(temp, destination);
                }
                finally { File.Delete(temp); }
            }
            finally { Array.Clear(plain, 0, plain.Length); }
        }
        public Profile Load(Guid id)
        {
            byte[] cipher = Profile.Read(PathFor(id), 1024 * 1024);
            byte[] plain = ProtectedData.Unprotect(cipher, id.ToByteArray(), DataProtectionScope.CurrentUser);
            try
            {
                string[] parts = Profile.Utf8.GetString(plain).Split(new[] {'\n'}, 2);
                var payload = parts[1].Split(new[] { '\0' }, 2);
                Profile p = Profile.Parse(payload[0]);
                if (payload.Length == 2)
                {
                    new RoutingPolicy(p, payload[1]);
                    p.Direct = payload[1];
                }
                p.Id = id;
                p.Name = parts[0];
                return p;
            }
            finally { Array.Clear(plain, 0, plain.Length); }
        }
    }
}
