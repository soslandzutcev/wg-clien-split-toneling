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
            Directory.CreateDirectory(folder);
            byte[] plain = Profile.Utf8.GetBytes(p.Name + "\n" + p.Config);
            try
            {
                byte[] cipher = ProtectedData.Protect(plain, p.Id.ToByteArray(), DataProtectionScope.CurrentUser);
                using (var file = new FileStream(PathFor(p.Id), FileMode.CreateNew, FileAccess.Write))
                    file.Write(cipher, 0, cipher.Length);
            }
            finally { Array.Clear(plain, 0, plain.Length); }
        }
        public Profile Load(Guid id)
        {
            byte[] cipher = Profile.Read(PathFor(id), Profile.Limit * 2);
            byte[] plain = ProtectedData.Unprotect(cipher, id.ToByteArray(), DataProtectionScope.CurrentUser);
            try
            {
                string[] parts = Profile.Utf8.GetString(plain).Split(new[] {'\n'}, 2);
                Profile p = Profile.Parse(parts[1]);
                p.Id = id;
                p.Name = parts[0];
                return p;
            }
            finally { Array.Clear(plain, 0, plain.Length); }
        }
    }
}
