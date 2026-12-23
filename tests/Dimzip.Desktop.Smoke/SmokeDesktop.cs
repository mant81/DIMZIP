using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

internal static class SmokeDesktop
{
    private const string WorkerArgument = "--isolated-wpf-worker";
    private const uint GenericAll = 0x10000000;
    private const uint UseStandardHandles = 0x00000100;
    private const uint DuplicateSameAccess = 0x00000002;
    private const uint WaitTimeout = 258;
    private const int UserObjectName = 2;

    internal static int Run(string[] args,Func<string[],int> runChecks)
    {
        try
        {
            if (args.Length>=2 && args[args.Length-2]==WorkerArgument)
            {
                var name=new StringBuilder(128);
                if (!GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),UserObjectName,name,name.Capacity*sizeof(char),out _)
                    || !string.Equals(name.ToString(),args[args.Length-1],StringComparison.Ordinal))
                    throw new InvalidOperationException("WPF checks require their isolated test desktop.");

                return runChecks(args.Take(args.Length-2).ToArray());
            }

            return StartWorker();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static int StartWorker()
    {
        var desktopName=$"DimzipSmoke-{Guid.NewGuid():N}";
        using var desktop=CreateDesktop(desktopName,null,IntPtr.Zero,0,GenericAll,IntPtr.Zero);
        if (desktop.IsInvalid) throw LastError("Could not create the isolated WPF test desktop.");

        using var stdin=InheritStandardHandle(-10);
        using var stdout=InheritStandardHandle(-11);
        using var stderr=InheritStandardHandle(-12);
        var startup=new StartupInfo
        {
            Size=Marshal.SizeOf<StartupInfo>(), Desktop=desktopName, Flags=UseStandardHandles,
            StdInput=stdin.DangerousGetHandle(), StdOutput=stdout.DangerousGetHandle(), StdError=stderr.DangerousGetHandle()
        };
        var command=new StringBuilder($"{Environment.CommandLine} {WorkerArgument} {desktopName}");
        if (!CreateProcess(System.Reflection.Assembly.GetExecutingAssembly().Location,command,IntPtr.Zero,IntPtr.Zero,true,0,IntPtr.Zero,null,ref startup,out var info))
            throw LastError("Could not start WPF on the isolated test desktop.");

        using var process=new SafeWaitHandle(info.Process,true);
        using var thread=new SafeWaitHandle(info.Thread,true);
        var waitResult=WaitForSingleObject(process,180000);
        if (waitResult==WaitTimeout)
        {
            if (!TerminateProcess(process,1)) throw LastError("Could not stop the timed-out WPF test process.");
            WaitForSingleObject(process,5000);
            throw new TimeoutException("The isolated WPF checks did not finish in three minutes.");
        }

        if (waitResult!=0 || !GetExitCodeProcess(process,out var exitCode))
            throw LastError("Could not read the isolated WPF test result.");
        return unchecked((int)exitCode);
    }

    private static SafeFileHandle InheritStandardHandle(int id)
    {
        var handle=GetStdHandle(id);
        if (handle==IntPtr.Zero || handle==new IntPtr(-1)) return new SafeFileHandle(IntPtr.Zero,true);
        var process=GetCurrentProcess();
        if (!DuplicateHandle(process,handle,process,out var duplicate,0,true,DuplicateSameAccess))
            throw LastError("Could not pass console handles to the isolated WPF test process.");
        return duplicate;
    }

    private static Win32Exception LastError(string message)
    {
        var error=Marshal.GetLastWin32Error();
        return new Win32Exception(error,$"{message} Windows error {error}.");
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public uint X, Y, Width, Height, XChars, YChars, FillAttribute, Flags;
        public ushort ShowWindow, ReservedSize;
        public IntPtr ReservedBytes, StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public IntPtr Process, Thread;
        public uint ProcessId, ThreadId;
    }

    [DllImport("user32.dll",EntryPoint="CreateDesktopW",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern DesktopHandle CreateDesktop(string name,string? device,IntPtr displayMode,uint flags,uint access,IntPtr securityAttributes);
    [DllImport("user32.dll",EntryPoint="GetUserObjectInformationW",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern bool GetUserObjectInformation(IntPtr handle,int index,StringBuilder value,int size,out int needed);
    [DllImport("user32.dll")] private static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int number);
    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool DuplicateHandle(IntPtr sourceProcess,IntPtr source,IntPtr targetProcess,out SafeFileHandle target,uint access,bool inherit,uint options);
    [DllImport("kernel32.dll",EntryPoint="CreateProcessW",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern bool CreateProcess(string? executable,StringBuilder command,IntPtr processAttributes,IntPtr threadAttributes,bool inheritHandles,
        uint flags,IntPtr environment,string? workingDirectory,ref StartupInfo startup,out ProcessInfo process);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern uint WaitForSingleObject(SafeWaitHandle handle,uint milliseconds);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetExitCodeProcess(SafeWaitHandle process,out uint exitCode);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool TerminateProcess(SafeWaitHandle process,uint exitCode);

    private sealed class DesktopHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private DesktopHandle() : base(ownsHandle:true) { }
        protected override bool ReleaseHandle() => CloseDesktop(handle);
        [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
    }
}
