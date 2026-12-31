using System;
using System.Collections.Generic;

namespace TownSuite.MsiCreator
{
    /// <summary>The -Platform values. MsiBuilder maps them onto WixSharp's Platform.</summary>
    internal enum TargetPlatform
    {
        x64,
        x86,
        arm64
    }

    /// <summary>The -InstallScope values. MsiBuilder maps them onto WixSharp's InstallScope.</summary>
    internal enum InstallScopeKind
    {
        perUser,
        perMachine,
        perUserOrMachine
    }

    internal class Config
    {
        public const string BackendWixSharp = "wixsharp";
        public const string BackendNfpm = "nfpm";

        public string CompanyName { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string ProductVersion { get; set; } = string.Empty;
        public string SrcBinDirectory { get; set; } = string.Empty;
        public string SrcZip { get; set; } = string.Empty;
        /// <summary>-Src / -SrcPath: a folder, .zip, .tar.zst, .tar.gz or .tar.</summary>
        public string Src { get; set; } = string.Empty;
        public string OutputDirectory { get; set; } = string.Empty;
        public string MainExecutable { get; set; } = string.Empty;
        public string ProductGuid { get; set; } = string.Empty;
        public TargetPlatform Platform { get; set; } = TargetPlatform.x64; // Default platform
        public string LicenseFile { get; set; } = System.IO.Path.Combine(AppContext.BaseDirectory, "LicenseTemplate.rtf"); // Default license file from running exe directory
        public string OutputType { get; set; } = "msi"; // Default output type
        public string UrlInfoAbout { get; set; } = string.Empty;
        public string UrlUpdateInfo { get; set; } = string.Empty;
        public bool IsService { get; set; } = false;
        public bool SideBySide { get; set; } = false;
        /// <summary>
        /// -CloseProcesses: image names besides the main executable that the NSIS installer and
        /// uninstaller close before touching the install folder (a bundled CLI, say).
        /// </summary>
        public List<string> CloseProcesses { get; } = new List<string>();
        /// <summary>
        /// -CloseOtherSessions: also kill copies running in other users' sessions (they cannot be asked
        /// to close). Off by default: those stop the install with exit code 3 instead.
        /// </summary>
        public bool CloseOtherSessions { get; set; } = false;

        /// <summary>
        /// -MsiBackend: what builds the msi. "wixsharp" (WiX, Windows only) is the default on the Windows
        /// builds; "nfpm" runs goreleaser's nFPM and is the only backend in the cross-platform build.
        /// -OutputType msix always uses nfpm.
        /// </summary>
        public string MsiBackend { get; set; } =
#if NO_WIXSHARP
            BackendNfpm;
#else
            BackendWixSharp;
#endif

        /// <summary>-NfpmPath: the nfpm executable. Empty: NFPM_PATH, then next to this tool, then the PATH.</summary>
        public string NfpmPath { get; set; } = string.Empty;

        /// <summary>
        /// -InstallDir (nfpm): the install folder under Program Files or %LOCALAPPDATA%\Programs. Empty means
        /// the product name. nFPM releases up to 2.49 take one folder name; "Company\Product" needs a release
        /// with goreleaser/nfpm#1242.
        /// </summary>
        public string InstallDir { get; set; } = string.Empty;

        /// <summary>-ShortcutIcon (nfpm msi): a PE file with icon resources, or "none". Empty: the main executable when it has an icon.</summary>
        public string ShortcutIcon { get; set; } = string.Empty;

        /// <summary>-Logo (msix): a PNG used for the package logo and the app tiles.</summary>
        public string Logo { get; set; } = string.Empty;

        /// <summary>-SignPfx (nfpm): sign the msi or msix with this PFX; its password comes from NFPM_PASSPHRASE.</summary>
        public string SignPfx { get; set; } = string.Empty;

        /// <summary>-TimestampUrl (nfpm msi): an RFC 3161 timestamp server for the signature.</summary>
        public string TimestampUrl { get; set; } = string.Empty;

#if NET48
        /// <summary>
        /// Valid values are "perUser" (default net48), "perMachine" or "perUserOrMachine" (default on .NET 8.0 or greater).
        /// </summary>
        public InstallScopeKind Scope { get; set; } = InstallScopeKind.perUser;
#else
        /// <summary>
        /// Valid values are "perUser", "perMachine" or "perUserOrMachine" (default on .NET 8.0 or greater).
        /// </summary>
        public InstallScopeKind Scope { get; set; } = InstallScopeKind.perUserOrMachine;
#endif

        /// <summary>Whether this run builds with nfpm: -MsiBackend nfpm, or an msix.</summary>
        public bool UsesNfpm =>
            OutputType == "msix" || (OutputType == "msi" && MsiBackend == BackendNfpm);

        /// <summary>
        /// The build to package. -Src wins, then -SrcZip (which beat -SrcBinDirectory before -Src existed),
        /// then -SrcBinDirectory.
        /// </summary>
        public string SourcePath()
        {
            if (!string.IsNullOrWhiteSpace(Src)) return Src;
            if (!string.IsNullOrWhiteSpace(SrcZip)) return SrcZip;
            return SrcBinDirectory;
        }

        public string InstallScopeToString()
        {
            return Scope.ToString();
        }

        public (bool Valid, string Message) IsValid()
        {
            var missingFields = new List<string>();

            if (string.IsNullOrWhiteSpace(CompanyName))
                missingFields.Add("CompanyName");

            if (string.IsNullOrWhiteSpace(LicenseFile))
                missingFields.Add("LicenseFile");

            if (string.IsNullOrWhiteSpace(ProductName))
                missingFields.Add("ProductName");

            if (string.IsNullOrWhiteSpace(ProductVersion))
                missingFields.Add("ProductVersion");

            if (string.IsNullOrWhiteSpace(SourcePath()))
                missingFields.Add("Src (or SrcZip / SrcBinDirectory)");

            if (string.IsNullOrWhiteSpace(OutputDirectory))
                missingFields.Add("OutputDirectory");

            if (string.IsNullOrWhiteSpace(MainExecutable))
                missingFields.Add("MainExecutable");

            if (string.IsNullOrWhiteSpace(ProductGuid))
                missingFields.Add("ProductGuid");

            if (OutputType != "msi" && OutputType != "wxs" && OutputType != "exe" && OutputType != "msix")
                missingFields.Add("OutputType (must be 'msi', 'wxs', 'exe' or 'msix')");

            if (missingFields.Count > 0)
            {
                return (false, $"Missing required fields: {string.Join(", ", missingFields)}");
            }

            var problems = new List<string>();

            if (MsiBackend != BackendWixSharp && MsiBackend != BackendNfpm)
                problems.Add("MsiBackend must be 'wixsharp' or 'nfpm'");
#if NO_WIXSHARP
            if (OutputType == "wxs" || (OutputType == "msi" && MsiBackend == BackendWixSharp))
                problems.Add("this build of msicreator has no WixSharp; use -MsiBackend nfpm (the Windows builds include WixSharp)");
#endif
            if (OutputType == "wxs" && MsiBackend == BackendNfpm)
                problems.Add("-OutputType wxs needs the wixsharp backend");

            if (UsesNfpm)
            {
                if (!Guid.TryParse(ProductGuid, out _))
                    problems.Add("ProductGuid must be a GUID: nfpm uses it as the msi upgrade code");
                if (SideBySide)
                    problems.Add("-SideBySide is not supported with nfpm, whose packages always upgrade older versions");
                if (OutputType == "msix" && string.IsNullOrWhiteSpace(Logo))
                    problems.Add("-OutputType msix needs -Logo <png>");
                if (OutputType == "msix" && IsService)
                    problems.Add("-IsService is not supported with -OutputType msix");
            }

            if (problems.Count > 0)
            {
                return (false, string.Join("; ", problems));
            }

            return (true, "");
        }
    }
}
