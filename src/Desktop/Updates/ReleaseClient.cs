using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WGSplit
{
    internal sealed class ReleaseClient
    {
        // Numeric identity stays with the project when the repository is renamed.
        const string Api = "https://api.github.com/repositories/1519400590/releases/";
        const int PackageLimit = 64 * 1024 * 1024;

        [DataContract]
        sealed class Release
        {
            [DataMember(IsRequired = true)] public string tag_name { get; set; }
            [DataMember(IsRequired = true)] public bool draft { get; set; }
            [DataMember(IsRequired = true)] public bool prerelease { get; set; }
            [DataMember(IsRequired = true)] public Asset[] assets { get; set; }
        }

        [DataContract]
        sealed class Asset
        {
            [DataMember] public long id { get; set; }
            [DataMember] public string name { get; set; }
            [DataMember] public long size { get; set; }
            [DataMember] public string digest { get; set; }
            [DataMember] public string state { get; set; }
        }

        readonly Asset package;
        public readonly Version Version;
        public string Name { get { string name = package.name; return name; } }

        ReleaseClient(Version version, Asset asset)
        {
            Version = version;
            package = asset;
        }

        public bool SamePackage(ReleaseClient other)
        {
            bool same = Version == other.Version && package.id == other.package.id &&
                package.size == other.package.size && package.digest == other.package.digest;
            return same;
        }

        internal static ReleaseClient Parse(byte[] json)
        {
            var serializer = new DataContractJsonSerializer(typeof(Release));
            Release release;
            using (var stream = new MemoryStream(json)) release = (Release)serializer.ReadObject(stream);
            Version version;
            if (release == null || release.draft || release.prerelease || release.assets == null ||
                string.IsNullOrEmpty(release.tag_name) || !release.tag_name.StartsWith("v", StringComparison.Ordinal) ||
                !System.Version.TryParse(release.tag_name.Substring(1), out version) ||
                version.Build < 0 || version.Revision >= 0 || release.tag_name != "v" + version)
                throw new InvalidDataException("Expected a stable release.");
            var name = "WGSplit-" + release.tag_name + "-x64.msi";
            var files = release.assets.Where(a => a != null && a.name == name).ToArray();
            if (files.Length != 1 || files[0].state != "uploaded" || files[0].id <= 0 ||
                files[0].size <= 0 || files[0].size > PackageLimit ||
                !Regex.IsMatch(files[0].digest ?? "", @"\Asha256:[a-f0-9]{64}\z"))
                throw new InvalidDataException("Missing or invalid installer metadata.");
            var result = new ReleaseClient(version, files[0]);
            return result;
        }

        internal static bool Trusted(Uri uri)
        {
            bool valid = uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
                uri.UserInfo.Length == 0 && (uri.Host == "api.github.com" || uri.Host == "github.com" ||
                uri.Host == "release-assets.githubusercontent.com" || uri.Host == "objects.githubusercontent.com");
            return valid;
        }

        static byte[] Fetch(Uri uri, bool binary)
        {
            var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
            using (var client = new HttpClient(handler))
            {
                client.Timeout = TimeSpan.FromSeconds(binary ? 90 : 15);
                client.MaxResponseContentBufferSize = binary ? PackageLimit : 1024 * 1024;
                client.DefaultRequestHeaders.UserAgent.ParseAdd("WG-Split-Windows");
                client.DefaultRequestHeaders.Accept.ParseAdd(binary ? "application/octet-stream" : "application/vnd.github+json");
                for (int hop = 0; hop < 5 && Trusted(uri); hop++)
                {
                    using (var response = client.GetAsync(uri).GetAwaiter().GetResult())
                    {
                        if (response.StatusCode == HttpStatusCode.OK)
                        {
                            var bytes = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                            return bytes;
                        }
                        if ((int)response.StatusCode < 300 || (int)response.StatusCode >= 400 ||
                            response.Headers.Location == null) throw new IOException("GitHub request failed.");
                        uri = new Uri(uri, response.Headers.Location);
                    }
                }
            }
            throw new IOException("Invalid download redirect.");
        }

        public static ReleaseClient Latest()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var latest = Parse(Fetch(new Uri(Api + "latest"), false));
            return latest;
        }

        internal void Verify(Stream file)
        {
            if (file.Length != package.size) throw new InvalidDataException("Wrong installer size.");
            using (var sha = SHA256.Create())
            {
                string hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                if (package.digest != "sha256:" + hash) throw new InvalidDataException("Wrong installer digest.");
            }
        }

        public Task<string> DownloadAsync(string folder)
        {
            // Attachment Services requires an STA. Keep both networking and Windows scanning off the UI thread.
            var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var worker = new Thread(() => {
                try { result.SetResult(Download(folder)); }
                catch (Exception ex) { result.SetException(ex); }
            }) { IsBackground = true };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            var task = result.Task;
            return task;
        }

        string Download(string folder)
        {
            var uri = new Uri(Api + "assets/" + package.id);
            var bytes = Fetch(uri, true);
            using (var input = new MemoryStream(bytes)) Verify(input);
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, Name);
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(bytes, 0, bytes.Length);
            try
            {
                WindowsDownload.Save(path, uri.AbsoluteUri);
                using (var stream = File.OpenRead(path)) Verify(stream);
            }
            catch { File.Delete(path); throw; }
            return path;
        }
    }
}
