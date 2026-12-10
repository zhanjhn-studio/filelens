using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace filelens.Services;

/// <summary>
/// Reports what this build actually is: the binary architecture it was compiled
/// for, the real CPU architecture of the machine, and whether the machine is
/// running the app through the emulation layer.
/// </summary>
/// <remarks>
/// Written for <c>filelens.exe --info</c> and for the crash log. On Windows on
/// ARM the difference between "an ARM64 build" and "an x64 build that happens
/// to run" is invisible from the UI, so it has to be printable.
/// </remarks>
internal static class BuildInfo
{
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);

    private const ushort IMAGE_FILE_MACHINE_UNKNOWN = 0x0000;
    private const ushort IMAGE_FILE_MACHINE_I386 = 0x014C;
    private const ushort IMAGE_FILE_MACHINE_AMD64 = 0x8664;
    private const ushort IMAGE_FILE_MACHINE_ARM64 = 0xAA64;

    /// <summary>Architecture this process's machine code was compiled for.</summary>
    internal static string ProcessArchitecture => Describe(RuntimeInformation.ProcessArchitecture);

    /// <summary>
    /// Architecture of the real CPU, taken from IsWow64Process2 so that an x64
    /// process under emulation still reports the ARM64 host.
    /// </summary>
    internal static string NativeArchitecture
    {
        get
        {
            try
            {
                if (IsWow64Process2(IntPtr.Zero, out _, out var native))
                {
                    return native switch
                    {
                        IMAGE_FILE_MACHINE_AMD64 => "x64",
                        IMAGE_FILE_MACHINE_ARM64 => "ARM64",
                        IMAGE_FILE_MACHINE_I386 => "x86",
                        IMAGE_FILE_MACHINE_UNKNOWN => "unknown",
                        _ => $"0x{native:X4}",
                    };
                }
            }
            catch { }
            return Describe(RuntimeInformation.OSArchitecture);
        }
    }

    /// <summary>
    /// True when an x64 build is running on an ARM64 device, i.e. the slower
    /// emulation path. Such an install still works, and <c>--info</c> says so
    /// plainly so a wrong package can be swapped for the native one.
    /// </summary>
    internal static bool IsEmulated =>
        RuntimeInformation.ProcessArchitecture == Architecture.X64 &&
        NativeArchitecture == "ARM64";

    private static string Describe(Architecture architecture) => architecture switch
    {
        Architecture.X64 => "x64",
        Architecture.Arm64 => "ARM64",
        Architecture.X86 => "x86",
        Architecture.Arm => "ARM",
        _ => "unknown",
    };

    /// <summary>
    /// Product version as stamped into the assembly, so a bug report can name
    /// the exact build without guessing from the download filename.
    /// </summary>
    internal static string Version
    {
        get
        {
            try
            {
                var asm = typeof(BuildInfo).Assembly;
                var info = asm.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>();
                if (!string.IsNullOrWhiteSpace(info?.InformationalVersion))
                {
                    // Strip any "+<commit sha>" build metadata suffix.
                    var v = info!.InformationalVersion!;
                    int plus = v.IndexOf('+');
                    return plus > 0 ? v[..plus] : v;
                }
                return asm.GetName().Version?.ToString(3) ?? "?";
            }
            catch { return "?"; }
        }
    }

    /// <summary>Multi-line report used by <c>--info</c>; goes straight to stdout.</summary>
    internal static string Report()
    {
        var sb = new StringBuilder();
        sb.AppendLine("FileLens 万览 — 运行信息");
        sb.AppendLine("--------------------------------------------");
        sb.AppendLine($"版本         : {Version}");
        sb.AppendLine($"程序架构     : {ProcessArchitecture}");
        sb.AppendLine($"本机 CPU     : {NativeArchitecture}");
        sb.AppendLine($"模拟层运行   : {(IsEmulated ? "是（建议改用 ARM64 版）" : "否")}");
        sb.AppendLine($"运行时版本   : {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"操作系统     : {RuntimeInformation.OSDescription}");
        sb.AppendLine($"进程位数     : {(Environment.Is64BitProcess ? 64 : 32)} 位");
        sb.AppendLine($"处理器核心数 : {Environment.ProcessorCount}");
        sb.AppendLine($"可执行文件   : {Environment.ProcessPath}");
        return sb.ToString();
    }
}
