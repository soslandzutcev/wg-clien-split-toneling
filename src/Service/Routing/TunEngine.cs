using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace WGSplit
{
    internal sealed class TunEngine : IDisposable
    {
        public const string Name = "WGSplit-TUN";
        public readonly TunDiagnostics Health = new TunDiagnostics();
        public readonly TunTraffic Traffic = new TunTraffic();
        Process process;
        JobHandle job;

        // x64 JOBOBJECT_EXTENDED_LIMIT_INFORMATION. Only LimitFlags is set.
        [StructLayout(LayoutKind.Explicit, Size = 144)]
        struct JobLimits { [FieldOffset(16)] public uint Flags; }

        sealed class JobHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            public JobHandle() : base(true) {}
            protected override bool ReleaseHandle() { bool closed = CloseHandle(handle); return closed; }
        }

        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] static extern JobHandle CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(JobHandle handle, int type, ref JobLimits limits, int length);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(JobHandle handle, IntPtr child);

        public bool Running
        {
            get
            {
                bool active = process != null && !process.HasExited;
                return active;
            }
        }

        static bool Ready()
        {
            bool up = NetworkInterface.GetAllNetworkInterfaces().Any(n => n.Name == Name &&
                n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().UnicastAddresses.Count > 0);
            return up;
        }

        internal static void WriteConfig(Process child, string config)
        {
            // Write UTF-8 bytes directly. Process.StandardInput may use an encoding with a BOM.
            byte[] data = Profile.Utf8.GetBytes(config);
            try
            {
                using (var input = child.StandardInput.BaseStream)
                {
                    if (!input.WriteAsync(data, 0, data.Length).Wait(15000)) throw new TimeoutException();
                }
            }
            finally { Array.Clear(data, 0, data.Length); }
        }

        internal static void PrepareConfigInput()
        {
            // .NET Framework creates and flushes its stdin writer before returning the process.
            // BOM-free UTF-16LE tells Console to skip SetConsoleCP, which requires an attached console.
            // WriteConfig uses the raw stream, so the child receives UTF-8.
            Console.InputEncoding = new UnicodeEncoding(false, false);
        }

        public void Start(string config)
        {
            if (Ready()) throw new IOException("TUN already active.");
            job = CreateJobObject(IntPtr.Zero, null);
            var limits = new JobLimits { Flags = 0x2000 }; // KILL_ON_JOB_CLOSE
            if (job.IsInvalid || !SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(typeof(JobLimits))))
                throw new IOException("Process supervision unavailable.");
            string folder = AppDomain.CurrentDomain.BaseDirectory;
            var start = new ProcessStartInfo(Path.Combine(folder, "sing-box.exe"), "run -c stdin") {
                WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            process = Process.Start(start);
            if (!AssignProcessToJobObject(job, process.Handle)) throw new IOException("Cannot supervise engine.");
            process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs entry) { Health.Observe(entry.Data); };
            process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs entry) { Health.Observe(entry.Data); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            // The child cannot start routing until the job owns it and stdin closes.
            WriteConfig(process, config);
            var timer = Stopwatch.StartNew();
            while (Running && timer.ElapsedMilliseconds < 15000)
            {
                if (Ready() && !process.WaitForExit(350))
                {
                    Traffic.Sample(null);
                    Health.Start();
                    return;
                }
                Thread.Sleep(100);
            }
            if (!Running)
            {
                process.WaitForExit();
                throw new IOException("The TUN engine exited during startup.");
            }
            throw new IOException("The TUN interface did not become ready.");
        }

        public void Dispose()
        {
            Health.Stop();
            if (job != null) job.Dispose();
            if (process == null) return;
            try
            {
                if (!process.WaitForExit(3000) && !process.HasExited)
                {
                    process.Kill();
                    process.WaitForExit(3000);
                }
            }
            finally { process.Dispose(); process = null; }
        }
    }
}
