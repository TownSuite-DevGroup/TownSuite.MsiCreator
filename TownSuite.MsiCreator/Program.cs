// Takes as input -CompanyName, -Product, -Version, -SrcBinDirectory, -OutputDirectory, and -MainExecutable
// and creates a WiX project to build an MSI installer for the product.
// The project structure includes directories for tools, documentation, and binaries.
// The output MSI will be placed in the specified output directory.
// The project is configured with a unique GUID for identification.
// The WiX project is built using the WixSharp library, which simplifies the creation of MSI installers in C#.
// With -MsiBackend nfpm, or -OutputType msix, goreleaser's nFPM builds the package instead (no WiX; runs on Linux).
// The project includes a main executable and a manual file in the documentation directory.
using System;
using System.Threading.Tasks;
using TownSuite.MsiCreator;

class Program
{

    public static async Task Main(string[] args)
    {

        var config = new Config();

        for (int i = 0; i<args.Length; i++)
        {
            if (string.Equals(args[i], "-CompanyName", StringComparison.OrdinalIgnoreCase))
            {
                config.CompanyName = args[i + 1];
            }
            else if (string.Equals(args[i], "-Product", StringComparison.OrdinalIgnoreCase))
            {
                config.ProductName = args[i + 1];
            }
            else if (string.Equals(args[i], "-Version", StringComparison.OrdinalIgnoreCase))
            {
                config.ProductVersion = args[i + 1];
            }
            else if (string.Equals(args[i], "-Src", StringComparison.OrdinalIgnoreCase)
                || string.Equals(args[i], "-SrcPath", StringComparison.OrdinalIgnoreCase))
            {
                config.Src = args[i + 1];
            }
            else if (string.Equals(args[i], "-SrcZip", StringComparison.OrdinalIgnoreCase))
            {
                config.SrcZip = args[i + 1];
            }
            else if (string.Equals(args[i], "-SrcBinDirectory", StringComparison.OrdinalIgnoreCase))
            {
                config.SrcBinDirectory = args[i + 1];
            }
            else if (string.Equals(args[i], "-OutputDirectory", StringComparison.OrdinalIgnoreCase))
            {
                config.OutputDirectory = args[i + 1];
            }
            else if (string.Equals(args[i], "-MainExecutable", StringComparison.OrdinalIgnoreCase))
            {
                config.MainExecutable = args[i + 1];
            }
            else if (string.Equals(args[i], "-ProductGuid", StringComparison.OrdinalIgnoreCase))
            {
                config.ProductGuid = args[i + 1];
            }
            else if (string.Equals(args[i], "-Platform", StringComparison.OrdinalIgnoreCase))
            {
                var platform = args[i + 1].ToLower();

                switch (platform)
                {
                    case "x64":
                        config.Platform = TargetPlatform.x64;
                        break;
                    case "x86":
                        config.Platform = TargetPlatform.x86;
                        break;
                    case "arm64":
                        config.Platform = TargetPlatform.arm64;
                        break;
                    default:
                        throw new ArgumentException("Invalid platform specified. Use x64, x86, or arm64.");
                }
            }
            else if (string.Equals(args[i], "-LicenseFile", StringComparison.OrdinalIgnoreCase))
            {
                config.LicenseFile = args[i + 1];
            }
            else if (string.Equals(args[i], "-OutputType", StringComparison.OrdinalIgnoreCase))
            {
                config.OutputType = args[i + 1].ToLower();
                if (config.OutputType != "msi" && config.OutputType != "wxs" && config.OutputType != "exe" && config.OutputType != "msix")
                {
                    Console.WriteLine("Invalid output type specified. Use 'msi', 'wxs', 'exe' or 'msix'.");
                    Environment.Exit(1);
                }
            }
            else if (string.Equals(args[i], "-MsiBackend", StringComparison.OrdinalIgnoreCase))
            {
                config.MsiBackend = args[i + 1].ToLowerInvariant();
            }
            else if (string.Equals(args[i], "-NfpmPath", StringComparison.OrdinalIgnoreCase))
            {
                config.NfpmPath = args[i + 1];
            }
            else if (string.Equals(args[i], "-InstallDir", StringComparison.OrdinalIgnoreCase))
            {
                config.InstallDir = args[i + 1];
            }
            else if (string.Equals(args[i], "-ShortcutIcon", StringComparison.OrdinalIgnoreCase))
            {
                config.ShortcutIcon = args[i + 1];
            }
            else if (string.Equals(args[i], "-Logo", StringComparison.OrdinalIgnoreCase))
            {
                config.Logo = args[i + 1];
            }
            else if (string.Equals(args[i], "-SignPfx", StringComparison.OrdinalIgnoreCase))
            {
                config.SignPfx = args[i + 1];
            }
            else if (string.Equals(args[i], "-TimestampUrl", StringComparison.OrdinalIgnoreCase))
            {
                config.TimestampUrl = args[i + 1];
            }
            else if (string.Equals(args[i], "-UrlInfoAbout", StringComparison.OrdinalIgnoreCase))
            {
                config.UrlInfoAbout = args[i + 1];
            }
            else if (string.Equals(args[i], "-UrlUpdateInfo", StringComparison.OrdinalIgnoreCase))
            {
                config.UrlUpdateInfo = args[i + 1];
            }
            else if (string.Equals(args[i], "-IsService", StringComparison.OrdinalIgnoreCase))
            {
                config.IsService = true;
            }
            else if (string.Equals(args[i], "-SideBySide", StringComparison.OrdinalIgnoreCase))
            {
                config.SideBySide = true;
            }
            else if (string.Equals(args[i], "-CloseProcesses", StringComparison.OrdinalIgnoreCase))
            {
                config.CloseProcesses.AddRange(NsisRunningProcesses.ParseList(args[i + 1]));
            }
            else if (string.Equals(args[i], "-CloseOtherSessions", StringComparison.OrdinalIgnoreCase))
            {
                config.CloseOtherSessions = true;
            }
            else if (string.Equals(args[i], "-InstallScope", StringComparison.OrdinalIgnoreCase))
            {
                string scope = args[i + 1].ToLower();
                if (scope == "peruser")
                {
                    config.Scope = InstallScopeKind.perUser;
                }
                else if (scope == "permachine")
                {
                    config.Scope = InstallScopeKind.perMachine;
                }
#if NET8_0_OR_GREATER
                else if (scope == "peruserormachine")
                {
                    config.Scope = InstallScopeKind.perUserOrMachine;
                }
#endif
                else
                {
#if NET8_0_OR_GREATER
                    config.Scope = InstallScopeKind.perUserOrMachine;
                    Console.WriteLine("Invalid install scope specified. Defaulting to 'perUserOrMachine'.");
#else
                    config.Scope = InstallScopeKind.perUser;
                    Console.WriteLine("Invalid install scope specified. Defaulting to 'perUser'.");
#endif
                }
            }
            else if (string.Equals(args[i], "-Help", StringComparison.OrdinalIgnoreCase) || string.Equals(args[i], "--help", StringComparison.OrdinalIgnoreCase))
            {
                PrintHelp();
                Environment.Exit(0);
            }
        }

        var validatinResult = config.IsValid();
        if (!validatinResult.Valid)
        {
            Console.WriteLine("Configuration is invalid. Missing or incorrect fields: " + validatinResult.Message);
            PrintHelp();
            Environment.Exit(1);
        }

        // -Src, -SrcZip and -SrcBinDirectory all name the build to package: a folder, a .zip, or a
        // .tar.zst / .tar.gz / .tar archive. An archive is extracted to a temporary folder that is removed
        // afterwards; a folder is used in place and never deleted.
        using (var source = SourceResolver.Resolve(config.SourcePath(), config.MainExecutable))
        {
            config.SrcBinDirectory = source.Directory;

            if (config.OutputType == "exe")
            {
                var nsisBuilder = new NsisBuilder(config);
                nsisBuilder.Build();
            }
            else if (config.UsesNfpm)
            {
                var nfpmBuilder = new NfpmBuilder(config);
                nfpmBuilder.Build();
            }
            else
            {
#if NO_WIXSHARP
                // Config.IsValid rejects the WixSharp backend in this build.
                throw new InvalidOperationException("This build of msicreator has no WixSharp.");
#else
                var msiBuilder = new MsiBuilder(config);
                msiBuilder.Build();
#endif
            }
        }
    }

    static void PrintHelp()
    {
        Console.WriteLine("Usage: MsiCreator.exe -CompanyName <CompanyName> -Product <ProductName> -Version <ProductVersion> -SrcBinDirectory <SourceBinaryDirectory> -OutputDirectory <OutputDirectory> -MainExecutable <MainExecutablePath> -ProductGuid <ProductGuid> [-Platform <x64|x86|arm64>] [-LicenseFile <LicenseFilePath>]");
        Console.WriteLine("Optional parameters:");
        Console.WriteLine("  -Src <Path> : The build to package: a folder, or a .zip, .tar.zst, .tar.gz or .tar archive (detected from its content).");
        Console.WriteLine("                An archive is extracted to a temporary folder; a single top-level folder is used as the root when the main executable is inside it.");
        Console.WriteLine("  -SrcZip <Path> : Same as -Src (kept for existing callers).");
        Console.WriteLine("  -Platform <x64|x86|arm64> : Specify the platform for the MSI (default is x64).");
        Console.WriteLine("  -LicenseFile <LicenseFilePath> : Path to the license file (default is 'LicenseTemplate.rtf').");
        Console.WriteLine("  -OutputType <msi|wxs|exe|msix> : Specify the output type (default is 'msi'; exe builds an NSIS installer; msix uses nfpm).");
        Console.WriteLine("  -MsiBackend <wixsharp|nfpm> : What builds the msi (default 'wixsharp' on Windows builds, 'nfpm' on the cross-platform build).");
        Console.WriteLine("                nfpm (https://nfpm.goreleaser.com, 2.49 or later) needs no WiX or Windows. Differences from wixsharp:");
        Console.WriteLine("                installs to %ProgramFiles%\\<InstallDir> or %LOCALAPPDATA%\\Programs\\<InstallDir>, a minimal install wizard");
        Console.WriteLine("                with no folder choice, no perUserOrMachine scope (per-machine is used), no -SideBySide, and no");
        Console.WriteLine("                service delayed start or restart-on-failure.");
        Console.WriteLine("  -NfpmPath <Path> : The nfpm executable (default: NFPM_PATH, then next to msicreator, then the PATH).");
        Console.WriteLine("  -InstallDir <Folder> : nfpm install folder name (default: the product name). 'Company\\Product' needs an nfpm release with goreleaser/nfpm#1242.");
        Console.WriteLine("  -ShortcutIcon <Path|none> : nfpm msi shortcut icon, an exe or dll with icon resources (default: the main executable if it has an icon).");
        Console.WriteLine("  -Logo <Png> : msix package and tile logo (required for -OutputType msix).");
        Console.WriteLine("  -SignPfx <Path> : nfpm: sign the msi or msix with this PFX. Its password is read from the NFPM_PASSPHRASE environment variable.");
        Console.WriteLine("  -TimestampUrl <URL> : nfpm msi: RFC 3161 timestamp server for the signature.");
        Console.WriteLine("  -UrlInfoAbout <URL> : URL for the 'Info About' link in the Control Panel.");
        Console.WriteLine("  -UrlUpdateInfo <URL> : URL for the 'Update Info' link in the Control Panel.");
        Console.WriteLine("  -IsService : Set this flag if the application is a Windows Service.");
        Console.WriteLine("  -SideBySide : Enable side-by-side installation. Each version installs to its own directory and can be uninstalled independently.");
        Console.WriteLine("  -InstallScope <perUser|perMachine|perUserOrMachine> : Specify the install scope (default is 'perUserOrMachine').");
        Console.WriteLine("  -CloseProcesses <a.exe;b.exe> : Extra executables the NSIS installer and uninstaller close before replacing or removing files.");
        Console.WriteLine("                The main executable is always closed; the user is asked first unless the installer runs silently (/S).");
        Console.WriteLine("  -CloseOtherSessions : Also kill copies running in other users' sessions (for unattended pushes). Off by default: they stop the install with exit code 3.");
        Console.WriteLine("  -Help or --help : Show this help message.");
        Console.WriteLine("Example: MsiCreator.exe -CompanyName 'My Company' -Product 'My Product' -Version '1.0.0' -SrcBinDirectory 'C:\\Path\\To\\Binaries' -OutputDirectory 'C:\\Path\\To\\Output' -MainExecutable 'MyProduct.exe' -ProductGuid '{GUID}'");
    }
}