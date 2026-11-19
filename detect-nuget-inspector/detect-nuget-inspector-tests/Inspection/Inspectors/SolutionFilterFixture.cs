using System.Diagnostics;
using System.IO.Compression;
using Blackduck.Detect.Nuget.Inspector.Inspection;
using Blackduck.Detect.Nuget.Inspector.Model;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace detect_nuget_inspector_tests.Inspection.Inspectors
{
    sealed class SolutionFilterFixture : IDisposable
    {
        // NuGet restore needs consistent project identities, without macOS /var vs /private/var aliases.
        private readonly string directory = Path.Combine(AppContext.BaseDirectory, "nuget-filter-" + Guid.NewGuid());
        public const string AId = "{11111111-1111-1111-1111-111111111111}";
        public const string BId = "{22222222-2222-2222-2222-222222222222}";

        public SolutionFilterFixture()
        {
            Write("NuGet.Config", "<configuration><packageSources><clear /></packageSources></configuration>");
            Write("A/A.csproj", "<Project />");
            Write("B/B.csproj", "<Project />");
            Write("A/project.json", """{"dependencies":{"Package.A":"1.2.3"}}""");
            Write("B/project.json", """{"dependencies":{"Package.B":"4.5.6"}}""");
            WriteSolution();
        }

        public string PathOf(string path) => Path.Combine(directory, path);
        public void Dispose() => Directory.Delete(directory, true);

        public string Write(string path, string content)
        {
            string fullPath = PathOf(path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, content);
            return fullPath;
        }

        public string Filter(string path, string solution, params string[] projects) =>
            Write(path, JsonConvert.SerializeObject(new { solution = new { path = solution, projects } }));

        public void WriteSolution(string path = "Full.sln", string prefix = "", bool ancillary = false, bool duplicateNames = false)
        {
            string extra = ancillary
                ? "Project(\"{2150E333-8FDC-42A3-9474-1A3956D46DE8}\") = \"folder\", \"folder\", \"{33333333-3333-3333-3333-333333333333}\"\n"
                  + "ProjectSection(SolutionItems) = preProject\nmetadata\\Directory.Packages.props = metadata\\Directory.Packages.props\nEndProjectSection\nEndProject\n"
                : "";
            Write(path, "Microsoft Visual Studio Solution File, Format Version 12.00\n" + extra
                + $"Project(\"{{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}}\") = \"{(duplicateNames ? "Shared" : "A")}\", \"{prefix}A/A.csproj\", \"{AId}\"\nEndProject\n"
                + $"Project(\"{{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}}\") = \"{(duplicateNames ? "Shared" : "B")}\", \"{prefix}B/B.csproj\", \"{BId}\"\nEndProject\n"
                + "Global\nGlobalSection(SolutionConfigurationPlatforms) = preSolution\nDebug|Any CPU = Debug|Any CPU\nEndGlobalSection\n"
                + "GlobalSection(ProjectConfigurationPlatforms) = postSolution\n"
                + string.Join("\n", new[] { AId, BId }.Select(id => $"{id}.Debug|Any CPU.ActiveCfg = Debug|Any CPU\n{id}.Debug|Any CPU.Build.0 = Debug|Any CPU"))
                + "\nEndGlobalSection\nEndGlobal\n");
        }

        public void CreateLocalPackage()
        {
            Directory.CreateDirectory(PathOf("feed"));
            using var archive = ZipFile.Open(PathOf("feed/FilterTest.Dependency.1.0.0.nupkg"), ZipArchiveMode.Create);
            using var writer = new StreamWriter(archive.CreateEntry("FilterTest.Dependency.nuspec").Open());
            writer.Write("""
                <package><metadata><id>FilterTest.Dependency</id><version>1.0.0</version>
                <authors>Test</authors><description>Offline filter test dependency</description></metadata></package>
                """);
        }

        public Container Result(string name = "TeamA") =>
            JObject.Parse(File.ReadAllText(PathOf($"output/{name}_inspection.json")))["Containers"]!.ToObject<List<Container>>()!.Single();

        public (int ExitCode, string Output) Inspect(string target, bool ignoreFailure = false) =>
            RunDotnet(typeof(InspectorExecutor).Assembly.Location, "--target_path=" + target, "--output_directory=" + PathOf("output"),
                "--nuget_config_path=" + PathOf("NuGet.Config"), "--packages_repo_url=",
                "--ignore_failure=" + ignoreFailure.ToString().ToLowerInvariant());

        public (int ExitCode, string Output) RunDotnet(params string[] arguments)
        {
            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
            };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                Assert.Fail("dotnet timed out: " + string.Join(" ", arguments) + "\n" + output.GetAwaiter().GetResult() + errors.GetAwaiter().GetResult());
            }
            return (process.ExitCode, output.GetAwaiter().GetResult() + errors.GetAwaiter().GetResult());
        }
    }
}
