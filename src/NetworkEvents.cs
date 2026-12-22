using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace LeiRoute
{
    // Optional real-time ETW consumer, Windows x64. Kernel-Network IPv4 send
    // events contain endpoint metadata, not packet contents. No ETL file.
    internal sealed class NetworkEvents : IDisposable
    {
        const string Name = "LeiRoute.EndpointWatch";
        static readonly Guid SessionId = new Guid("a1509303-7363-4261-af1f-5379ad0363b4");
        static readonly Guid Provider = new Guid("7dd42a49-5329-4832-8dfd-43d979153a88");
        const uint RealTime = 0x100, NoPerProcessor = 0x10000000;
        const ulong Invalid = UInt64.MaxValue;
        const short SendTcp = 10, SendUdp = 42;
        readonly Func<int, long, bool> matches;
        readonly Action<int, long, uint, int, bool> observe;
        readonly Callback callback;
        ulong session, trace = Invalid;
        IntPtr namePtr;
        Thread worker;
        volatile bool ended;
        internal bool Ended { get { return ended; } }

        internal NetworkEvents(bool includeTcp, Func<int, long, bool> matches,
            Action<int, long, uint, int, bool> observe)
        {
            this.matches = matches;
            this.observe = observe;
            callback = OnEvent;
            try
            {
                var properties = Properties.New();
                ulong handle;
                Check(StartTraceW(out handle, Name, ref properties));
                session = handle;
                namePtr = Marshal.StringToHGlobalUni(Name);
                var input = new LogFile {
                    LoggerName = namePtr, ProcessTraceMode = 0x10000100, // EVENT_RECORD | REAL_TIME
                    EventRecordCallback = Marshal.GetFunctionPointerForDelegate(callback)
                };
                trace = OpenTraceW(ref input);
                if (trace == Invalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                EnableSends(includeTcp);
                worker = new Thread(Consume) { IsBackground = true, Name = "LeiRoute endpoints" };
                worker.Start();
            }
            catch { Dispose(); throw; }
        }

        // Only the single installed monitor calls this, after taking its lock.
        // Recover a previous crash only if both session name and GUID match.
        internal static void Recover()
        {
            var props = Properties.New();
            props.Id = Guid.Empty;
            if (ControlTraceW(0, Name, ref props, 0) == 0 && props.Id == SessionId)
            {
                props = Properties.New();
                ControlTraceW(0, Name, ref props, 1);
            }
        }

        private void EnableSends(bool includeTcp)
        {
            IntPtr ids = Marshal.AllocHGlobal(8), descriptor = Marshal.AllocHGlobal(16);
            try
            {
                Marshal.WriteInt32(ids, 1 | ((includeTcp ? 2 : 1) << 16)); // FilterIn, Reserved, Count
                Marshal.WriteInt16(ids, 4, SendUdp);
                Marshal.WriteInt16(ids, 6, SendTcp);
                Marshal.WriteIntPtr(descriptor, ids);
                Marshal.WriteInt32(descriptor, 8, includeTcp ? 8 : 6);
                Marshal.WriteInt32(descriptor, 12, unchecked((int)0x80000200)); // EVENT_FILTER_TYPE_EVENT_ID
                var enable = new Parameters { Version = 2, Filters = descriptor, Count = 1 };
                Guid provider = Provider;
                Check(EnableTraceEx2(session, ref provider, 1, 4, 0x10, 0, 5000, ref enable));
            }
            finally { Marshal.FreeHGlobal(descriptor); Marshal.FreeHGlobal(ids); }
        }

        private void Consume()
        {
            try
            {
                ulong handle = trace;
                ProcessTrace(ref handle, 1, IntPtr.Zero, IntPtr.Zero);
            }
            finally { ended = true; }
        }

        private void OnEvent(ref Record record)
        {
            // v0 UserData starts with PID, size, daddr, saddr and dport.
            // ProcessTrace converts timestamps to UTC FILETIME by default.
            try
            {
                if (record.ProviderId != Provider || record.Version != 0 ||
                    (record.Id != SendUdp && record.Id != SendTcp) ||
                    record.Length < 20 || record.Data == IntPtr.Zero) return;
                int pid = Marshal.ReadInt32(record.Data);
                if (!matches(pid, record.Time)) return;
                int port = (Marshal.ReadByte(record.Data, 16) << 8) | Marshal.ReadByte(record.Data, 17);
                observe(pid, record.Time, (uint)Marshal.ReadInt32(record.Data, 8), port, record.Id == SendTcp);
            }
            catch { ended = true; } // Never unwind a managed exception across an ETW callback.
        }

        public void Dispose()
        {
            if (session != 0)
            {
                var props = Properties.New();
                ControlTraceW(session, null, ref props, 1);
                session = 0;
            }
            if (trace != Invalid)
            {
                CloseTrace(trace);
                trace = Invalid;
            }
            if (worker != null && worker.IsAlive) worker.Join(3000);
            if (namePtr != IntPtr.Zero) { Marshal.FreeHGlobal(namePtr); namePtr = IntPtr.Zero; }
            GC.KeepAlive(callback);
        }

        static void Check(uint status) { if (status != 0) throw new Win32Exception((int)status); }

        // evntrace.h and evntcons.h, native x64 layouts. Properties includes
        // trailing space for the session name returned by ControlTraceW.
        [StructLayout(LayoutKind.Explicit, Size = 1144)]
        struct Properties
        {
            [FieldOffset(0)] internal uint Size;
            [FieldOffset(24)] internal Guid Id;
            [FieldOffset(40)] internal uint Clock;
            [FieldOffset(44)] internal uint Flags;
            [FieldOffset(48)] internal uint BufferKB;
            [FieldOffset(52)] internal uint Minimum;
            [FieldOffset(56)] internal uint Maximum;
            [FieldOffset(64)] internal uint Mode;
            [FieldOffset(68)] internal uint Flush;
            [FieldOffset(116)] internal uint LoggerOffset;
            internal static Properties New()
            {
                return new Properties { Size = 1144, Id = SessionId, Clock = 1, Flags = 0x20000,
                    BufferKB = 32, Minimum = 4, Maximum = 16, Mode = RealTime | NoPerProcessor,
                    Flush = 1, LoggerOffset = 120 };
            }
        }

        [StructLayout(LayoutKind.Explicit, Size = 448)]
        struct LogFile
        {
            [FieldOffset(8)] internal IntPtr LoggerName;
            [FieldOffset(28)] internal uint ProcessTraceMode;
            [FieldOffset(424)] internal IntPtr EventRecordCallback;
        }

        [StructLayout(LayoutKind.Explicit, Size = 48)]
        struct Parameters
        {
            [FieldOffset(0)] internal uint Version;
            [FieldOffset(32)] internal IntPtr Filters;
            [FieldOffset(40)] internal uint Count;
        }

        [StructLayout(LayoutKind.Explicit, Size = 112)]
        struct Record
        {
            [FieldOffset(16)] internal long Time;
            [FieldOffset(24)] internal Guid ProviderId;
            [FieldOffset(40)] internal ushort Id;
            [FieldOffset(42)] internal byte Version;
            [FieldOffset(86)] internal ushort Length;
            [FieldOffset(96)] internal IntPtr Data;
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        delegate void Callback(ref Record record);

        const string Dll = "advapi32.dll";
        [DllImport(Dll, ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern uint StartTraceW(out ulong handle, string name, ref Properties properties);
        [DllImport(Dll, ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern uint ControlTraceW(ulong handle, string name, ref Properties properties, uint code);
        [DllImport(Dll, ExactSpelling = true, SetLastError = true)]
        static extern ulong OpenTraceW(ref LogFile file);
        [DllImport(Dll)] static extern uint EnableTraceEx2(ulong session, ref Guid provider, uint controlCode,
            byte level, ulong any, ulong all, uint timeout, ref Parameters parameters);
        [DllImport(Dll)] static extern uint ProcessTrace(ref ulong handle, uint count, IntPtr start, IntPtr end);
        [DllImport(Dll)] static extern uint CloseTrace(ulong handle);
    }
}
