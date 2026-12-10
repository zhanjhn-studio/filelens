using System.Runtime.InteropServices;

namespace FileLens.Setup;

/// <summary>The CPU architecture a payload file was built for.</summary>
internal enum Arch
{
    Unknown,
    X86,
    X64,
    Arm64,
}

/// <summary>
/// Architecture facts the installer has to act on: which payload is embedded,
/// which payload this machine can actually run, and whether the .NET runtime
/// the app needs (Windows App SDK) is present natively.
/// </summary>
internal static class Architecture
{
    // Microsoft's guidance for Windows App SDK deployment is explicit that the
    // machine architecture must come from IsWow64Process2: the older
    // GetNativeSystemInfo / PROCESSOR_ARCHITECTURE route reports a translated
    // value under emulation on Windows on ARM, which is exactly the case this
    // installer has to get right.
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);

    private const ushort IMAGE_FILE_MACHINE_UNKNOWN = 0x0000;
    private const ushort IMAGE_FILE_MACHINE_I386 = 0x014C;
    private const ushort IMAGE_FILE_MACHINE_AMD64 = 0x8664;
    private const ushort IMAGE_FILE_MACHINE_ARM64 = 0xAA64;

    /// <summary>Architecture of the machine, read natively rather than through emulation.</summary>
    internal static Arch Os
    {
        get
        {
            try
            {
                // pid 0 means "this process"; nativeMachine is the real CPU.
                if (IsWow64Process2(IntPtr.Zero, out _, out var native))
                    return FromMachine(native);
            }
            catch { }

            // Pre-Windows 10 1709 style fallback.
            return RuntimeInformation.OSArchitecture switch
            {
                System.Runtime.InteropServices.Architecture.X64 => Arch.X64,
                System.Runtime.InteropServices.Architecture.Arm64 => Arch.Arm64,
                System.Runtime.InteropServices.Architecture.X86 => Arch.X86,
                _ => Arch.Unknown,
            };
        }
    }

    /// <summary>
    /// Architecture this installer exe itself was compiled for. On an ARM64 PC
    /// running an x64 installer under emulation this reports x64, which is how
    /// the mismatch is detected.
    /// </summary>
    internal static Arch Self => RuntimeInformation.ProcessArchitecture switch
    {
        System.Runtime.InteropServices.Architecture.X64 => Arch.X64,
        System.Runtime.InteropServices.Architecture.Arm64 => Arch.Arm64,
        System.Runtime.InteropServices.Architecture.X86 => Arch.X86,
        _ => Arch.Unknown,
    };

    private static Arch FromMachine(ushort machine) => machine switch
    {
        IMAGE_FILE_MACHINE_I386 => Arch.X86,
        IMAGE_FILE_MACHINE_AMD64 => Arch.X64,
        IMAGE_FILE_MACHINE_ARM64 => Arch.Arm64,
        _ => Arch.Unknown,
    };

    internal static string ToRid(this Arch arch) => arch switch
    {
        Arch.X64 => "win-x64",
        Arch.Arm64 => "win-arm64",
        Arch.X86 => "win-x86",
        _ => "未知",
    };

    internal static string ToText(this Arch arch) => arch switch
    {
        Arch.X64 => "x64",
        Arch.Arm64 => "ARM64",
        Arch.X86 => "x86",
        _ => "未知",
    };

    /// <summary>
    /// True when this machine can only run <paramref name="payload"/> through
    /// the emulation layer: an x64 build on an ARM64 device. It would start,
    /// but every preview would pay the translation cost, so the installer
    /// steers the user to the native package instead.
    /// </summary>
    internal static bool RunsEmulated(Arch payload) =>
        payload == Arch.X64 && Os == Arch.Arm64;

    /// <summary>
    /// Reads the machine type straight out of an exe's PE header, so an install
    /// left behind by a differently-architected installer can be recognised.
    /// </summary>
    internal static Arch OfExecutable(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            if (stream.Length < 0x40) return Arch.Unknown;

            stream.Position = 0x3C;
            int peOffset = reader.ReadInt32();
            if (peOffset <= 0 || peOffset + 6 > stream.Length) return Arch.Unknown;

            stream.Position = peOffset;
            if (reader.ReadUInt32() != 0x00004550) return Arch.Unknown; // "PE\0\0"

            return reader.ReadUInt16() switch
            {
                0x014C => Arch.X86,
                0x8664 => Arch.X64,
                0xAA64 => Arch.Arm64,
                _ => Arch.Unknown,
            };
        }
        catch
        {
            return Arch.Unknown;
        }
    }
}
