using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using TownSuite.MsiCreator;

namespace TownSuite.MsiCreator.Tests
{
    [TestFixture]
    public class NfpmBuilderTests
    {
        private const string ProductGuid = "ee85df4f-6f19-4d3a-85bd-91b94657650f";
        private string _root = null!;
        private string _build = null!;
        private string _work = null!;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "nfpmbuilder-" + Guid.NewGuid().ToString("N"));
            _build = Path.Combine(_root, "build");
            _work = Path.Combine(_root, "work");
            Directory.CreateDirectory(Path.Combine(_build, "lib"));
            Directory.CreateDirectory(_work);
            File.WriteAllText(Path.Combine(_build, "Example.exe"), "not a real exe");
            File.WriteAllText(Path.Combine(_build, "lib", "a.dll"), "dll");
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private Config NewConfig(Action<Config> change = null!)
        {
            var config = new Config
            {
                CompanyName = "TownSuite",
                ProductName = "Example App",
                ProductVersion = "26.12.0",
                SrcBinDirectory = _build,
                OutputDirectory = Path.Combine(_root, "out"),
                MainExecutable = "Example.exe",
                ProductGuid = ProductGuid,
                MsiBackend = Config.BackendNfpm,
                Scope = InstallScopeKind.perUser,
                UrlInfoAbout = "https://example.com",
                UrlUpdateInfo = "https://example.com/update",
            };
            change?.Invoke(config);
            return config;
        }

        private JsonElement CreateConfig(Config config) =>
            JsonDocument.Parse(new NfpmBuilder(config).CreateConfig(_work)).RootElement;

        [Test]
        public void PerUserApplication()
        {
            var root = CreateConfig(NewConfig());

            Assert.That(root.GetProperty("name").GetString(), Is.EqualTo("Example-App"));
            Assert.That(root.GetProperty("version").GetString(), Is.EqualTo("26.12.0"));
            Assert.That(root.GetProperty("arch").GetString(), Is.EqualTo("amd64"));
            Assert.That(root.GetProperty("vendor").GetString(), Is.EqualTo("TownSuite"));
            Assert.That(root.GetProperty("homepage").GetString(), Is.EqualTo("https://example.com"));

            var tree = root.GetProperty("contents")[0];
            Assert.That(tree.GetProperty("src").GetString(), Is.EqualTo(Path.GetFullPath(_build)));
            Assert.That(tree.GetProperty("dst").GetString(), Is.EqualTo("/"));
            Assert.That(tree.GetProperty("type").GetString(), Is.EqualTo("tree"));

            var msi = root.GetProperty("msi");
            Assert.That(msi.GetProperty("product_name").GetString(), Is.EqualTo("Example App"));
            Assert.That(msi.GetProperty("manufacturer").GetString(), Is.EqualTo("TownSuite"));
            Assert.That(msi.GetProperty("upgrade_code").GetString(), Is.EqualTo("{EE85DF4F-6F19-4D3A-85BD-91B94657650F}"));
            Assert.That(msi.GetProperty("install_dir").GetString(), Is.EqualTo("Example App"));
            Assert.That(msi.GetProperty("per_user").GetBoolean(), Is.True);
            Assert.That(msi.GetProperty("minimal_ui").GetBoolean(), Is.True);
            Assert.That(msi.GetProperty("properties").GetProperty("ARPURLUPDATEINFO").GetString(), Is.EqualTo("https://example.com/update"));
            Assert.That(msi.TryGetProperty("services", out _), Is.False);

            var shortcuts = msi.GetProperty("shortcuts").EnumerateArray().ToList();
            Assert.That(shortcuts.Select(s => s.GetProperty("directory").GetString()), Is.EqualTo(new[] { "DesktopFolder", "ProgramMenuFolder" }));
            Assert.That(shortcuts.All(s => s.GetProperty("target").GetString() == "/Example.exe"));
            // The fake exe has no icon resources, so no icon is set.
            Assert.That(shortcuts.Any(s => s.TryGetProperty("icon", out _)), Is.False);
        }

        [Test]
        public void LicenseIsInstalledAsPlainText()
        {
            string rtf = Path.Combine(_root, "license.rtf");
            File.WriteAllText(rtf, @"{\rtf1\ansi{\fonttbl{\f0 Arial;}}\f0 Terms \u8217?n conditions\par Second line}");
            var root = CreateConfig(NewConfig(c => c.LicenseFile = rtf));

            var license = root.GetProperty("contents").EnumerateArray().Single(c => c.TryGetProperty("type", out var t) && t.GetString() == "license");
            Assert.That(license.GetProperty("dst").GetString(), Is.EqualTo("/EULA.txt"));
            Assert.That(File.ReadAllText(license.GetProperty("src").GetString()!),
                Is.EqualTo("Terms \u2019n conditions" + Environment.NewLine + "Second line"));
        }

        [Test]
        public void LicenseAvoidsAFileTheBuildHas()
        {
            File.WriteAllText(Path.Combine(_build, "EULA.txt"), "the app's own");
            string txt = Path.Combine(_root, "license.txt");
            File.WriteAllText(txt, "Plain licence\n");
            var root = CreateConfig(NewConfig(c => c.LicenseFile = txt));

            var license = root.GetProperty("contents").EnumerateArray().Single(c => c.TryGetProperty("type", out var t) && t.GetString() == "license");
            Assert.That(license.GetProperty("dst").GetString(), Is.EqualTo("/EULA-installer.txt"));
            Assert.That(File.ReadAllText(license.GetProperty("src").GetString()!), Is.EqualTo("Plain licence"));
        }

        [Test]
        public void Service()
        {
            var root = CreateConfig(NewConfig(c =>
            {
                c.IsService = true;
                c.Scope = InstallScopeKind.perMachine;
                c.Platform = TargetPlatform.x86;
            }));

            Assert.That(root.GetProperty("arch").GetString(), Is.EqualTo("386"));
            var msi = root.GetProperty("msi");
            Assert.That(msi.GetProperty("per_user").GetBoolean(), Is.False);
            Assert.That(msi.TryGetProperty("shortcuts", out _), Is.False);
            var service = msi.GetProperty("services")[0];
            Assert.That(service.GetProperty("name").GetString(), Is.EqualTo("Example App"));
            Assert.That(service.GetProperty("executable").GetString(), Is.EqualTo("/Example.exe"));
            Assert.That(service.GetProperty("start_type").GetString(), Is.EqualTo("auto"));
            Assert.That(service.GetProperty("description").GetString(), Is.EqualTo("TownSuite - Example App"));
        }

        [Test]
        public void PerUserOrMachineBuildsPerMachineWithAWarning()
        {
            var config = NewConfig(c => c.Scope = InstallScopeKind.perUserOrMachine);
            var root = CreateConfig(config);

            Assert.That(root.GetProperty("msi").GetProperty("per_user").GetBoolean(), Is.False);
            Assert.That(new NfpmBuilder(config).Warnings(), Has.Some.Contains("per-user-or-machine"));
        }

        [Test]
        public void InstallDirAndSignature()
        {
            string pfx = Path.Combine(_root, "cert.pfx");
            var root = CreateConfig(NewConfig(c =>
            {
                c.InstallDir = @"TownSuite\Example App";
                c.SignPfx = pfx;
                c.TimestampUrl = "http://timestamp.example.com";
            }));

            var msi = root.GetProperty("msi");
            Assert.That(msi.GetProperty("install_dir").GetString(), Is.EqualTo(@"TownSuite\Example App"));
            Assert.That(msi.GetProperty("signature").GetProperty("pfx_file").GetString(), Is.EqualTo(pfx));
            Assert.That(msi.GetProperty("signature").GetProperty("timestamp_url").GetString(), Is.EqualTo("http://timestamp.example.com"));
        }

        [Test]
        public void Msix()
        {
            string logo = Path.Combine(_root, "logo.png");
            File.WriteAllBytes(logo, new byte[] { 0x89, 0x50, 0x4e, 0x47 });
            var root = CreateConfig(NewConfig(c =>
            {
                c.OutputType = "msix";
                c.Logo = logo;
            }));

            Assert.That(root.TryGetProperty("msi", out _), Is.False);
            var contents = root.GetProperty("contents").EnumerateArray().ToList();
            Assert.That(contents.Any(c => c.GetProperty("dst").GetString() == "/Assets/logo.png"
                && c.GetProperty("src").GetString() == logo), "the logo is packaged where the manifest points");
            var msix = root.GetProperty("msix");
            Assert.That(msix.GetProperty("properties").GetProperty("logo").GetString(), Is.EqualTo("Assets/logo.png"));
            Assert.That(msix.GetProperty("properties").GetProperty("publisher_display_name").GetString(), Is.EqualTo("TownSuite"));
            var app = msix.GetProperty("applications")[0];
            Assert.That(app.GetProperty("id").GetString(), Is.EqualTo("ExampleApp"));
            Assert.That(app.GetProperty("executable").GetString(), Is.EqualTo("Example.exe"));
            Assert.That(app.GetProperty("visual_elements").GetProperty("square44x44_logo").GetString(), Is.EqualTo("Assets/logo.png"));
            Assert.That(new NfpmBuilder(NewConfig(c => c.OutputType = "msix")).Warnings(), Is.Empty);
        }

        [Test]
        public void ConfigIsJsonWithEscapedStrings()
        {
            var config = NewConfig(c => c.ProductName = "Quote \" Back\\slash\tTab");
            var root = CreateConfig(config);
            Assert.That(root.GetProperty("msi").GetProperty("product_name").GetString(), Is.EqualTo("Quote \" Back\\slash\tTab"));
        }

        [TestCase("Example App", "Example-App")]
        [TestCase("TownSuite Financial (x64)", "TownSuite-Financial-x64")]
        [TestCase("Ünïcode", "n-code")]
        [TestCase("A", "A-app")]
        public void PackageName(string product, string expected) =>
            Assert.That(NfpmBuilder.PackageName(product), Is.EqualTo(expected));

        [TestCase("Example App", "ExampleApp")]
        [TestCase("1Password", "App1Password")]
        [TestCase("My.App 2", "My.App2")]
        public void ApplicationId(string product, string expected) =>
            Assert.That(NfpmBuilder.ApplicationId(product), Is.EqualTo(expected));

        [Test]
        public void RtfToText()
        {
            const string rtf = @"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}}{\colortbl;\red0\green0\blue0;}"
                + @"{\*\generator Writer;}{\info{\title Ignored}}"
                + @"\pard\f0\fs24 It\'92s \'93quoted\'94 \endash  braces \{ \} and a slash \\.\par"
                + "\n" + @"Unicode \u233? and\tab tab.\line Next \ldblquote end\rdblquote}";
            Assert.That(NfpmBuilder.RtfToText(rtf), Is.EqualTo(
                "It\u2019s \u201cquoted\u201d \u2013 braces { } and a slash \\." + Environment.NewLine
                + "Unicode \u00e9 and\ttab." + Environment.NewLine + "Next \u201cend\u201d"));
        }

        [Test]
        public void DefaultLicenseTemplateBecomesReadableText()
        {
            string template = Path.Combine(TestContext.CurrentContext.TestDirectory, "LicenseTemplate.rtf");
            string text = NfpmBuilder.RtfToText(File.ReadAllText(template));
            Assert.That(text, Is.Not.Empty);
            Assert.That(text, Does.Not.Contain("\\").And.Not.Contain("{").And.Not.Contain("Liberation Serif").And.Not.Contain("LibreOffice"));
        }

        [Test]
        public void HasIconResourcesRejectsNonPeFiles()
        {
            Assert.That(NfpmBuilder.HasIconResources(Path.Combine(_build, "Example.exe")), Is.False);
            Assert.That(NfpmBuilder.HasIconResources(Path.Combine(_build, "missing.exe")), Is.False);
        }

        [Test]
        public void ExplicitShortcutIconMustHaveIcons()
        {
            var config = NewConfig(c => c.ShortcutIcon = Path.Combine(_build, "lib", "a.dll"));
            Assert.Throws<ArgumentException>(() => new NfpmBuilder(config).CreateConfig(_work));

            var none = CreateConfig(NewConfig(c => c.ShortcutIcon = "none"));
            Assert.That(none.GetProperty("msi").GetProperty("shortcuts")[0].TryGetProperty("icon", out _), Is.False);
        }

        [Test]
        public void Validation()
        {
            Assert.That(NewConfig().IsValid().Valid, Is.True);
            Assert.That(NewConfig(c => c.SideBySide = true).IsValid().Message, Does.Contain("SideBySide"));
            Assert.That(NewConfig(c => c.ProductGuid = "not-a-guid").IsValid().Message, Does.Contain("GUID"));
            Assert.That(NewConfig(c => c.OutputType = "msix").IsValid().Message, Does.Contain("-Logo"));
            Assert.That(NewConfig(c => c.OutputType = "wxs").IsValid().Message, Does.Contain("wixsharp"));
            Assert.That(NewConfig(c => c.MsiBackend = "wix").IsValid().Message, Does.Contain("MsiBackend"));
            Assert.That(NewConfig(c => { c.OutputType = "msix"; c.Logo = "x.png"; c.IsService = true; }).IsValid().Message, Does.Contain("IsService"));
            // The WixSharp backend ignores the nfpm-only rules.
            Assert.That(NewConfig(c => { c.MsiBackend = Config.BackendWixSharp; c.SideBySide = true; }).IsValid().Valid, Is.True);
        }

        /// <summary>Builds real packages when nfpm is installed (CI installs it); skipped otherwise.</summary>
        [TestCase("msi")]
        [TestCase("msix")]
        public void BuildsWithNfpm(string outputType)
        {
            try { NfpmBuilder.FindNfpm(string.Empty); }
            catch (FileNotFoundException) { Assert.Ignore("nfpm is not installed"); }

            string logo = Path.Combine(_root, "logo.png");
            File.WriteAllBytes(logo, Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="));
            var config = NewConfig(c =>
            {
                c.OutputType = outputType;
                c.Logo = logo;
                c.LicenseFile = Path.Combine(TestContext.CurrentContext.TestDirectory, "LicenseTemplate.rtf");
            });
            Assert.That(config.IsValid().Valid, Is.True, config.IsValid().Message);

            string output = new NfpmBuilder(config).Build();

            Assert.That(Path.GetFileName(output), Is.EqualTo($"Example App_26.12.0.{outputType}"));
            byte[] head = File.ReadAllBytes(output).Take(4).ToArray();
            byte[] expected = outputType == "msi"
                ? new byte[] { 0xd0, 0xcf, 0x11, 0xe0 } // compound file (Windows Installer database)
                : new byte[] { 0x50, 0x4b, 0x03, 0x04 }; // zip (MSIX container)
            Assert.That(head, Is.EqualTo(expected));
        }
    }
}
