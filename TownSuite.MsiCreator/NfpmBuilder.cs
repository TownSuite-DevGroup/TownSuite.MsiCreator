using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace TownSuite.MsiCreator
{
    /// <summary>
    /// Builds an msi or msix with goreleaser's nFPM (https://nfpm.goreleaser.com): writes an nfpm config
    /// for the build and runs "nfpm pkg". nFPM writes the Windows Installer database and the MSIX container
    /// itself, so this needs no WiX, Wine or Windows.
    /// </summary>
    internal class NfpmBuilder
    {
        private readonly Config _config;

        public NfpmBuilder(Config config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
        }

        private bool IsMsix => _config.OutputType == "msix";

        public string Build()
        {
            if (string.IsNullOrWhiteSpace(_config.SrcBinDirectory) || !Directory.Exists(_config.SrcBinDirectory))
                throw new DirectoryNotFoundException($"Source directory not found: {_config.SrcBinDirectory}");

            Directory.CreateDirectory(_config.OutputDirectory);
            string packager = IsMsix ? "msix" : "msi";
            string outFile = Path.GetFullPath(Path.Combine(_config.OutputDirectory,
                $"{_config.ProductName}_{_config.ProductVersion}.{packager}"));

            string nfpm = FindNfpm(_config.NfpmPath);
            foreach (var warning in Warnings())
                Console.WriteLine("warning: " + warning);

            string work = Path.Combine(Path.GetTempPath(), "msicreator-nfpm-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                string configPath = Path.Combine(work, "nfpm.yaml");
                File.WriteAllText(configPath, CreateConfig(work), new UTF8Encoding(false));
                Run(nfpm, $"pkg --packager {packager} --config \"{configPath}\" --target \"{outFile}\"", work);
            }
            finally
            {
                try { Directory.Delete(work, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            Console.WriteLine(outFile);
            return outFile;
        }

        /// <summary>
        /// What the nfpm package does differently from the WixSharp one, printed before the build.
        /// </summary>
        internal IEnumerable<string> Warnings()
        {
            if (IsMsix)
                yield break;
            if (_config.Scope == InstallScopeKind.perUserOrMachine)
                yield return "nfpm has no per-user-or-machine mode; building a per-machine msi (-InstallScope perUser builds a per-user one).";
            yield return $"nfpm installs to {InstallRootDescription()}\\{InstallDir()}, not {WixSharpInstallDescription()}.";
            if (_config.IsService)
                yield return "nfpm does not set delayed auto start or restart-on-failure for the service.";
        }

        private string InstallRootDescription() =>
            _config.Scope == InstallScopeKind.perUser ? "%LOCALAPPDATA%\\Programs" : "%ProgramFiles%";

        private string WixSharpInstallDescription() =>
            (_config.Scope == InstallScopeKind.perUser ? "%LOCALAPPDATA%" : "%ProgramFiles%")
            + $"\\{_config.CompanyName}\\{_config.ProductName} as the WixSharp backend does";

        private string InstallDir() =>
            string.IsNullOrWhiteSpace(_config.InstallDir) ? _config.ProductName : _config.InstallDir;

        /// <summary>
        /// The nfpm config for this build, as JSON (which nfpm's YAML parser reads). Files it needs besides
        /// the build, such as the plain-text licence, are written to <paramref name="workDir"/>.
        /// </summary>
        internal string CreateConfig(string workDir)
        {
            string src = Path.GetFullPath(_config.SrcBinDirectory);
            string mainExe = _config.MainExecutable.Replace('\\', '/').TrimStart('/');
            string description = $"{_config.CompanyName} - {_config.ProductName}";

            var contents = new List<object>
            {
                new JsonObject { { "src", src }, { "dst", "/" }, { "type", "tree" } }
            };

            var root = new JsonObject
            {
                { "name", PackageName(_config.ProductName) },
                { "version", _config.ProductVersion },
                { "arch", NfpmArch(_config.Platform) },
                { "maintainer", _config.CompanyName },
                { "vendor", _config.CompanyName },
                { "description", description },
            };
            if (!string.IsNullOrWhiteSpace(_config.UrlInfoAbout))
                root.Add("homepage", _config.UrlInfoAbout); // nfpm writes it as ARPURLINFOABOUT
            root.Add("contents", contents);

            if (IsMsix)
            {
                string logo = "Assets/" + Path.GetFileName(_config.Logo);
                contents.Add(new JsonObject { { "src", Path.GetFullPath(_config.Logo) }, { "dst", "/" + logo } });

                var msix = new JsonObject
                {
                    { "properties", new JsonObject
                        {
                            { "display_name", _config.ProductName },
                            { "publisher_display_name", _config.CompanyName },
                            { "logo", logo },
                        }
                    },
                    { "applications", new List<object>
                        {
                            new JsonObject
                            {
                                { "id", ApplicationId(_config.ProductName) },
                                { "executable", mainExe },
                                { "visual_elements", new JsonObject
                                    {
                                        { "display_name", _config.ProductName },
                                        { "description", description },
                                        { "square150x150_logo", logo },
                                        { "square44x44_logo", logo },
                                    }
                                },
                            }
                        }
                    },
                };
                if (!string.IsNullOrWhiteSpace(_config.SignPfx))
                    msix.Add("signature", new JsonObject { { "pfx_file", Path.GetFullPath(_config.SignPfx) } });
                root.Add("msix", msix);
                return JsonObject.Serialize(root);
            }

            string license = LicenseText();
            if (license.Length > 0)
            {
                string licensePath = Path.Combine(workDir, "LICENSE.txt");
                File.WriteAllText(licensePath, license, new UTF8Encoding(false));
                contents.Add(new JsonObject { { "src", licensePath }, { "dst", "/" + LicenseFileName(src) }, { "type", "license" } });
            }

            var msi = new JsonObject
            {
                { "product_name", _config.ProductName },
                { "manufacturer", _config.CompanyName },
                // WixSharp uses -ProductGuid as the upgrade code too, so either backend upgrades the other's installs.
                { "upgrade_code", Guid.Parse(_config.ProductGuid).ToString("B").ToUpperInvariant() },
                { "install_dir", InstallDir() },
                { "per_user", _config.Scope == InstallScopeKind.perUser },
                { "minimal_ui", true },
            };
            if (!string.IsNullOrWhiteSpace(_config.UrlUpdateInfo))
                msi.Add("properties", new JsonObject { { "ARPURLUPDATEINFO", _config.UrlUpdateInfo } });

            if (_config.IsService)
            {
                msi.Add("services", new List<object>
                {
                    new JsonObject
                    {
                        { "name", _config.ProductName },
                        { "display_name", _config.ProductName },
                        { "executable", "/" + mainExe },
                        { "description", description },
                        { "start_type", "auto" },
                    }
                });
            }
            else
            {
                string icon = ResolveShortcutIcon(Path.Combine(src, _config.MainExecutable));
                var shortcuts = new List<object>();
                foreach (var directory in new[] { "DesktopFolder", "ProgramMenuFolder" })
                {
                    var shortcut = new JsonObject
                    {
                        { "name", _config.ProductName },
                        { "target", "/" + mainExe },
                        { "directory", directory },
                        { "description", description },
                    };
                    if (icon.Length > 0)
                        shortcut.Add("icon", icon);
                    shortcuts.Add(shortcut);
                }
                msi.Add("shortcuts", shortcuts);
            }

            if (!string.IsNullOrWhiteSpace(_config.SignPfx))
            {
                var signature = new JsonObject { { "pfx_file", Path.GetFullPath(_config.SignPfx) } };
                if (!string.IsNullOrWhiteSpace(_config.TimestampUrl))
                    signature.Add("timestamp_url", _config.TimestampUrl);
                msi.Add("signature", signature);
            }

            root.Add("msi", msi);
            return JsonObject.Serialize(root);
        }

        /// <summary>The licence as plain text: nfpm's install wizard shows it in a plain text control.</summary>
        private string LicenseText()
        {
            if (string.IsNullOrWhiteSpace(_config.LicenseFile) || !File.Exists(_config.LicenseFile))
                return string.Empty;
            string text = File.ReadAllText(_config.LicenseFile);
            return text.TrimStart().StartsWith(@"{\rtf", StringComparison.Ordinal) ? RtfToText(text) : text.Trim();
        }

        /// <summary>The licence is installed too (nfpm installs every content); avoid a file the build already has.</summary>
        private static string LicenseFileName(string src) =>
            File.Exists(Path.Combine(src, "EULA.txt")) ? "EULA-installer.txt" : "EULA.txt";

        private string ResolveShortcutIcon(string mainExePath)
        {
            if (string.Equals(_config.ShortcutIcon, "none", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            if (!string.IsNullOrWhiteSpace(_config.ShortcutIcon))
            {
                if (!HasIconResources(_config.ShortcutIcon))
                    throw new ArgumentException($"-ShortcutIcon {_config.ShortcutIcon} must be an exe or dll with icon resources (a raw .ico is not supported by msi advertised shortcuts).");
                return Path.GetFullPath(_config.ShortcutIcon);
            }
            if (HasIconResources(mainExePath))
                return Path.GetFullPath(mainExePath);
            Console.WriteLine($"warning: {_config.MainExecutable} has no icon resources, so the shortcuts get the default icon (-ShortcutIcon sets one).");
            return string.Empty;
        }

        /// <summary>nfpm's package name: letters, digits, '.', '-' (the MSIX identity name rules).</summary>
        internal static string PackageName(string productName)
        {
            var sb = new StringBuilder();
            foreach (char c in productName)
                sb.Append(c < 128 && (char.IsLetterOrDigit(c) || c == '.' || c == '-') ? c : '-');
            string name = sb.ToString().Trim('-', '.');
            while (name.Contains("--"))
                name = name.Replace("--", "-");
            return name.Length >= 3 ? name : (name + "-app").TrimStart('-');
        }

        /// <summary>An MSIX application Id: a letter, then letters, digits and '.'.</summary>
        internal static string ApplicationId(string productName)
        {
            var sb = new StringBuilder();
            foreach (char c in productName)
                if (c < 128 && (char.IsLetterOrDigit(c) || c == '.'))
                    sb.Append(c);
            string id = sb.ToString().Trim('.');
            return id.Length > 0 && char.IsLetter(id[0]) ? id : "App" + id;
        }

        internal static string NfpmArch(TargetPlatform platform)
        {
            switch (platform)
            {
                case TargetPlatform.x86: return "386";
                case TargetPlatform.arm64: return "arm64";
                default: return "amd64";
            }
        }

        /// <summary>
        /// The text of an RTF document: groups that are not text (font and colour tables, styles, \* destinations)
        /// are skipped, \par and \line become line breaks, and \'hh and \uN become characters.
        /// </summary>
        internal static string RtfToText(string rtf)
        {
            var skipDestinations = new HashSet<string>(StringComparer.Ordinal)
            {
                "fonttbl", "colortbl", "stylesheet", "info", "pict", "header", "footer", "headerl", "headerr",
                "footerl", "footerr", "xmlnstbl", "listtable", "listoverridetable", "rsidtbl", "generator",
                "themedata", "colorschememapping", "latentstyles", "datastore", "fldinst",
            };
            var sb = new StringBuilder();
            var skipStack = new Stack<bool>();
            bool skip = false;
            int ucSkip = 1, pendingSkip = 0;
            bool groupStart = false;
            int i = 0;
            while (i < rtf.Length)
            {
                char c = rtf[i];
                if (c == '{')
                {
                    skipStack.Push(skip);
                    groupStart = true;
                    i++;
                    continue;
                }
                if (c == '}')
                {
                    skip = skipStack.Count > 0 ? skipStack.Pop() : false;
                    groupStart = false;
                    i++;
                    continue;
                }
                if (c == '\\')
                {
                    i++;
                    if (i >= rtf.Length) break;
                    char n = rtf[i];
                    if (n == '*' && groupStart) { skip = true; i++; continue; }
                    if (n == '\\' || n == '{' || n == '}')
                    {
                        if (!skip && pendingSkip-- <= 0) sb.Append(n);
                        groupStart = false;
                        i++;
                        continue;
                    }
                    if (n == '\'')
                    {
                        if (i + 2 < rtf.Length && int.TryParse(rtf.Substring(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int b))
                        {
                            if (!skip && pendingSkip-- <= 0) sb.Append(Windows1252(b));
                            i += 3;
                        }
                        else
                        {
                            i++;
                        }
                        groupStart = false;
                        continue;
                    }
                    if (!char.IsLetter(n))
                    {
                        if (n == '~' && !skip) sb.Append('\u00a0');
                        else if (n == '_' && !skip) sb.Append('-');
                        groupStart = false;
                        i++;
                        continue;
                    }
                    int start = i;
                    while (i < rtf.Length && char.IsLetter(rtf[i])) i++;
                    string word = rtf.Substring(start, i - start);
                    int numStart = i;
                    if (i < rtf.Length && (rtf[i] == '-' || char.IsDigit(rtf[i]))) i++;
                    while (i < rtf.Length && char.IsDigit(rtf[i])) i++;
                    string num = rtf.Substring(numStart, i - numStart);
                    if (i < rtf.Length && rtf[i] == ' ') i++; // the delimiter space belongs to the control word

                    if (groupStart && skipDestinations.Contains(word))
                        skip = true;
                    else if (!skip)
                    {
                        switch (word)
                        {
                            case "par":
                            case "line":
                                sb.Append('\n');
                                break;
                            case "tab":
                                sb.Append('\t');
                                break;
                            case "endash": sb.Append('\u2013'); break;
                            case "emdash": sb.Append('\u2014'); break;
                            case "bullet": sb.Append('\u2022'); break;
                            case "lquote": sb.Append('\u2018'); break;
                            case "rquote": sb.Append('\u2019'); break;
                            case "ldblquote": sb.Append('\u201c'); break;
                            case "rdblquote": sb.Append('\u201d'); break;
                            case "uc":
                                int.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out ucSkip);
                                break;
                            case "u":
                                if (int.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
                                {
                                    sb.Append((char)(code < 0 ? code + 65536 : code));
                                    pendingSkip = ucSkip;
                                }
                                break;
                        }
                    }
                    groupStart = false;
                    continue;
                }
                if (c == '\r' || c == '\n')
                {
                    i++;
                    continue;
                }
                if (!skip)
                {
                    if (pendingSkip > 0) pendingSkip--;
                    else sb.Append(c);
                }
                groupStart = false;
                i++;
            }

            var lines = sb.ToString().Split('\n').Select(l => l.TrimEnd());
            return string.Join(Environment.NewLine, lines).Trim();
        }

        /// <summary>
        /// A Windows-1252 byte (the code page RTF \'hh escapes use in practice) as a character. It matches
        /// Latin-1 except 0x80-0x9F, where Word and LibreOffice put curly quotes, dashes and the euro sign.
        /// </summary>
        private static char Windows1252(int b)
        {
            const string high = "\u20ac\u0081\u201a\u0192\u201e\u2026\u2020\u2021\u02c6\u2030\u0160\u2039\u0152\u008d\u017d\u008f"
                + "\u0090\u2018\u2019\u201c\u201d\u2022\u2013\u2014\u02dc\u2122\u0161\u203a\u0153\u009d\u017e\u0178";
            return b >= 0x80 && b <= 0x9f ? high[b - 0x80] : (char)b;
        }

        /// <summary>
        /// Whether a file is a PE image with RT_ICON and RT_GROUP_ICON resources: what nfpm accepts as an
        /// advertised shortcut's icon.
        /// </summary>
        internal static bool HasIconResources(string path)
        {
            try
            {
                byte[] d = File.ReadAllBytes(path);
                if (d.Length < 64 || d[0] != 'M' || d[1] != 'Z') return false;
                int pe = BitConverter.ToInt32(d, 0x3c);
                if (pe < 0 || pe + 24 > d.Length || d[pe] != 'P' || d[pe + 1] != 'E' || d[pe + 2] != 0 || d[pe + 3] != 0) return false;
                int sections = BitConverter.ToUInt16(d, pe + 6);
                int optionalSize = BitConverter.ToUInt16(d, pe + 20);
                int optional = pe + 24;
                if (optional + optionalSize > d.Length) return false;
                ushort magic = BitConverter.ToUInt16(d, optional);
                int dirs = magic == 0x20b ? optional + 112 : magic == 0x10b ? optional + 96 : -1;
                if (dirs < 0 || dirs + 24 > optional + optionalSize) return false;
                uint rva = BitConverter.ToUInt32(d, dirs + 16); // data directory 2: resources
                uint size = BitConverter.ToUInt32(d, dirs + 20);
                if (rva == 0 || size < 16) return false;

                int table = optional + optionalSize;
                for (int s = 0; s < sections; s++)
                {
                    int h = table + s * 40;
                    if (h + 40 > d.Length) return false;
                    uint va = BitConverter.ToUInt32(d, h + 12);
                    uint rawSize = BitConverter.ToUInt32(d, h + 16);
                    uint rawPtr = BitConverter.ToUInt32(d, h + 20);
                    if (rva < va || rva - va + size > rawSize) continue;
                    long dir = rawPtr + (rva - va);
                    if (dir + 16 > d.Length) return false;
                    int count = BitConverter.ToUInt16(d, (int)dir + 12) + BitConverter.ToUInt16(d, (int)dir + 14);
                    bool icon = false, group = false;
                    for (int e = 0; e < count; e++)
                    {
                        long entry = dir + 16 + e * 8L;
                        if (entry + 8 > d.Length) return false;
                        uint id = BitConverter.ToUInt32(d, (int)entry);
                        uint offset = BitConverter.ToUInt32(d, (int)entry + 4);
                        if ((offset & 0x80000000) == 0) continue;
                        icon |= id == 3;   // RT_ICON
                        group |= id == 14; // RT_GROUP_ICON
                    }
                    return icon && group;
                }
                return false;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
        }

        /// <summary>
        /// The nfpm executable: -NfpmPath, then NFPM_PATH, then next to this tool, then the PATH.
        /// </summary>
        internal static string FindNfpm(string configured)
        {
            string exe = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "nfpm.exe" : "nfpm";
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(configured))
            {
                if (File.Exists(configured)) return Path.GetFullPath(configured);
                throw new FileNotFoundException($"-NfpmPath {configured} does not exist.");
            }
            string fromEnv = Environment.GetEnvironmentVariable("NFPM_PATH");
            if (!string.IsNullOrWhiteSpace(fromEnv))
                candidates.Add(fromEnv);
            candidates.Add(Path.Combine(AppContext.BaseDirectory, exe));
            string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (var dir in path.Split(new[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries))
            {
                try { candidates.Add(Path.Combine(dir.Trim().Trim('"'), exe)); }
                catch (ArgumentException) { }
            }
            foreach (var candidate in candidates)
                if (File.Exists(candidate))
                    return Path.GetFullPath(candidate);
            throw new FileNotFoundException(
                $"{exe} not found. Install nFPM 2.49 or later (https://nfpm.goreleaser.com/install/), put it on the PATH or next to msicreator, or pass -NfpmPath.");
        }

        private static void Run(string fileName, string arguments, string workingDirectory)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = workingDirectory
            };
            using (var p = new Process { StartInfo = psi })
            {
                p.OutputDataReceived += (sender, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Console.WriteLine(e.Data); };
                p.ErrorDataReceived += (sender, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Console.WriteLine(e.Data); };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                if (p.ExitCode != 0)
                    throw new Exception($"nfpm failed with exit code {p.ExitCode}");
            }
        }

        /// <summary>An ordered JSON object, enough to write an nfpm config without a JSON library on net48.</summary>
        internal sealed class JsonObject : IEnumerable<KeyValuePair<string, object>>
        {
            private readonly List<KeyValuePair<string, object>> _items = new List<KeyValuePair<string, object>>();

            public void Add(string key, object value) => _items.Add(new KeyValuePair<string, object>(key, value));

            public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => _items.GetEnumerator();

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

            public static string Serialize(object value)
            {
                var sb = new StringBuilder();
                Write(sb, value, 0);
                sb.Append('\n');
                return sb.ToString();
            }

            private static void Write(StringBuilder sb, object value, int indent)
            {
                switch (value)
                {
                    case null:
                        sb.Append("null");
                        break;
                    case bool b:
                        sb.Append(b ? "true" : "false");
                        break;
                    case string s:
                        WriteString(sb, s);
                        break;
                    case JsonObject o:
                        sb.Append('{');
                        bool first = true;
                        foreach (var item in o)
                        {
                            sb.Append(first ? "\n" : ",\n").Append(' ', (indent + 1) * 2);
                            WriteString(sb, item.Key);
                            sb.Append(": ");
                            Write(sb, item.Value, indent + 1);
                            first = false;
                        }
                        if (!first) sb.Append('\n').Append(' ', indent * 2);
                        sb.Append('}');
                        break;
                    case IEnumerable list:
                        sb.Append('[');
                        bool firstItem = true;
                        foreach (var item in list)
                        {
                            sb.Append(firstItem ? "\n" : ",\n").Append(' ', (indent + 1) * 2);
                            Write(sb, item, indent + 1);
                            firstItem = false;
                        }
                        if (!firstItem) sb.Append('\n').Append(' ', indent * 2);
                        sb.Append(']');
                        break;
                    default:
                        throw new ArgumentException($"Cannot write a {value.GetType()} as JSON.");
                }
            }

            private static void WriteString(StringBuilder sb, string s)
            {
                sb.Append('"');
                foreach (char c in s)
                {
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            else sb.Append(c);
                            break;
                    }
                }
                sb.Append('"');
            }
        }
    }
}
