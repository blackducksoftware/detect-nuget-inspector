using Newtonsoft.Json;

namespace detect_nuget_inspector_tests.Inspection.Inspectors
{
    [TestClass]
    public class SolutionFilterTests
    {
        private SolutionFilterFixture fixture = null!;

        [TestInitialize]
        public void Setup() => fixture = new SolutionFilterFixture();

        [TestCleanup]
        public void Cleanup() => fixture.Dispose();

        [DataTestMethod]
        [DataRow("filters/nested/TeamA.slnf", @"..\..\Full.sln", @"A\A.csproj")]
        [DataRow("TeamA.slnf", @"solutions\Full.sln", "../A/A.csproj")]
        public void ResolvesPathsRelativeToFilterAndSolution(string filterPath, string solutionPath, string projectPath)
        {
            fixture.WriteSolution("solutions/Full.sln", "../");
            string filter = fixture.Filter(filterPath, solutionPath, projectPath);
            var run = fixture.Inspect(filter);
            Assert.AreEqual(0, run.ExitCode, run.Output);
            Assert.AreEqual("A", fixture.Result().Children.Single().Name);
            StringAssert.Contains(run.Output, filter);
            StringAssert.Contains(run.Output, "Full.sln");
            StringAssert.Contains(run.Output, "1 selected project(s)");
        }

        [DataTestMethod]
        [DataRow("{broken json", "Cannot read solution filter")]
        [DataRow("""{"solution":{"projects":[]}}""", "no valid solution.path")]
        [DataRow("""{"solution":{"path":"Missing.sln","projects":[]}}""", "Missing.sln")]
        [DataRow("""{"solution":{"path":"Full.sln","projects":["A/A.csproj","C.csproj"]}}""", "is not in solution")]
        [DataRow("""{"solution":{"path":"Full.sln","projects":["A/A.csproj","B/B.csproj"]}}""", "does not exist")]
        public void InvalidInputFailsBeforeInspectionEvenWithIgnoreFailure(string json, string expected)
        {
            File.Delete(fixture.PathOf("B/B.csproj"));
            string filter = fixture.Write("TeamA.slnf", json);
            foreach (bool ignoreFailure in new[] { false, true })
            {
                var run = fixture.Inspect(filter, ignoreFailure);
                Assert.AreNotEqual(0, run.ExitCode, run.Output);
                StringAssert.Contains(run.Output, expected);
                StringAssert.Contains(run.Output, filter);
                Assert.IsFalse(run.Output.Contains("Processing Project:"), run.Output);
                Assert.IsFalse(Directory.Exists(fixture.PathOf("output")), run.Output);
            }
        }

        [TestMethod]
        public void EmptyFilterDoesNotInspectEvenAncillaryEntries()
        {
            fixture.WriteSolution(ancillary: true);
            fixture.Write("metadata/Directory.Packages.props", "must not be parsed");
            var run = fixture.Inspect(fixture.Filter("TeamA.slnf", "Full.sln"));
            Assert.AreEqual(0, run.ExitCode, run.Output);
            Assert.AreEqual(0, fixture.Result().Children.Count);
            StringAssert.Contains(run.Output, "selects no projects; returning an empty result");
            Assert.IsFalse(run.Output.Contains("Processing Project:"), run.Output);
        }

        [TestMethod]
        public void AcceptsCommentsAndTrailingCommasLikeMsbuild()
        {
            fixture.WriteSolution();
            string filter = fixture.Write("TeamA.slnf", """
                {
                  // Select only A.
                  "solution": {
                    "path": "Full.sln",
                    "projects": [
                      "A/A.csproj",
                    ],
                  },
                }
                """);

            var run = fixture.Inspect(filter);

            Assert.AreEqual(0, run.ExitCode, run.Output);
            Assert.AreEqual("A", fixture.Result().Children.Single().Name);
        }

        [TestMethod]
        public void FilteringPreservesOrderMetadataAndIdsButIgnoresUnselectedArtifacts()
        {
            fixture.WriteSolution(ancillary: true, duplicateNames: true);
            fixture.Write("metadata/Directory.Packages.props", """<Project><ItemGroup><PackageVersion Include="Central" Version="1.0.0" /></ItemGroup></Project>""");
            fixture.Write("folder/Directory.Packages.props", "<Project />");
            var fullRun = fixture.Inspect(fixture.PathOf("Full.sln"));
            Assert.AreEqual(0, fullRun.ExitCode, fullRun.Output);
            var full = fixture.Result("Full");
            CollectionAssert.AreEqual(new[] { "Directory.Packages", "folder", SolutionFilterFixture.AId, SolutionFilterFixture.BId },
                full.Children.Select(child => child.Name).ToArray());
            Assert.AreEqual("Package.A", full.Children[2].Dependencies.Single().Name);
            Assert.AreEqual("Package.B", full.Children[3].Dependencies.Single().Name);

            fixture.Write("B/obj/project.assets.json", "stale invalid assets must not be read");
            var run = fixture.Inspect(fixture.Filter("TeamA.slnf", "Full.sln", "A/A.csproj"));
            Assert.AreEqual(0, run.ExitCode, run.Output);
            var expected = full.Children.Where(child => child.Name != SolutionFilterFixture.BId);
            Assert.AreEqual(JsonConvert.SerializeObject(expected), JsonConvert.SerializeObject(fixture.Result().Children));
            Assert.AreEqual("Central", fixture.Result().Children[0].PackagePropertyPackages.Single().Name);
        }

        [DataTestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void WarnsForEachUnrestoredSelectedProject(bool usesPackagesConfig)
        {
            fixture.WriteSolution("solutions/Full.sln", "../");
            fixture.Write("A/A.csproj", """
                <Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
                  <ItemGroup><ProjectReference Include="..\B\B.csproj" /><ProjectReference Include="../B/B.csproj" /></ItemGroup>
                </Project>
                """);
            if (usesPackagesConfig) fixture.Write("A/packages.config", "<packages />");
            string filter = fixture.Filter("TeamA.slnf", @"solutions\Full.sln", "../A/A.csproj");
            var run = fixture.Inspect(filter);
            Assert.AreEqual(0, run.ExitCode, run.Output);
            string warning = run.Output.Split('\n').Single(line => line.Contains("was inspected without restore output")).TrimEnd('\r');
            string a = Path.GetFullPath(fixture.PathOf("A/A.csproj"));
            Assert.AreEqual($"Warning: Project '{a}' was inspected without restore output (obj/project.assets.json), so referenced projects outside the solution filter and their dependencies may be missing. Restore before scanning (where supported) or add the referenced projects to the solution filter.", warning);
            Assert.AreEqual(1, fixture.Result().Children.Count);
            Assert.IsFalse(fixture.Result().Children[0].Dependencies.Any(dependency => dependency.Name == "B"));

            string allProjectsFilter = fixture.Filter("TeamA.slnf", @"solutions\Full.sln", "../A/A.csproj", "../B/B.csproj");
            run = fixture.Inspect(allProjectsFilter);
            Assert.AreEqual(0, run.ExitCode, run.Output);
            Assert.AreEqual(2, run.Output.Split('\n').Count(line => line.Contains("was inspected without restore output")));

            run = fixture.Inspect(fixture.PathOf("solutions/Full.sln"));
            Assert.AreEqual(0, run.ExitCode, run.Output);
            Assert.IsFalse(run.Output.Contains("was inspected without restore output"), run.Output);
        }

        [TestMethod]
        public void RestoreUsingFilterPreservesAToBAndPackagesWithoutWarning()
        {
            fixture.CreateLocalPackage();
            File.Delete(fixture.PathOf("A/project.json"));
            File.Delete(fixture.PathOf("B/project.json"));
            fixture.Write("A/A.csproj", """
                <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
                <ItemGroup><ProjectReference Include="../B/B.csproj" /></ItemGroup></Project>
                """);
            fixture.Write("B/B.csproj", """
                <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
                <ItemGroup><PackageReference Include="FilterTest.Dependency" Version="1.0.0" /></ItemGroup></Project>
                """);
            string filter = fixture.Filter("TeamA.slnf", "Full.sln", @"A\A.csproj");
            var restore = fixture.RunDotnet("restore", filter, "--source", fixture.PathOf("feed"),
                "--packages", fixture.PathOf("packages"), "-p:NuGetAudit=false");
            Assert.AreEqual(0, restore.ExitCode, restore.Output);
            Assert.IsTrue(File.Exists(fixture.PathOf("A/obj/project.assets.json")), restore.Output);
            foreach (bool usePropsMerge in new[] { false, true })
            {
                if (usePropsMerge) fixture.Write("A/Directory.Packages.props", "<Project />");
                var run = fixture.Inspect(filter);
                Assert.AreEqual(0, run.ExitCode, run.Output);
                var a = fixture.Result().Children.Single();
                Assert.AreEqual("A", a.Name);
                Assert.IsTrue(a.Dependencies.Any(dependency => dependency.Name == "B"),
                    run.Output + JsonConvert.SerializeObject(a));
                var b = a.Packages.Single(package => package.PackageId.Name == "B");
                Assert.IsTrue(b.Dependencies.Any(dependency => dependency.Name == "FilterTest.Dependency"));
                Assert.IsTrue(a.Packages.Any(package => package.PackageId.Name == "FilterTest.Dependency"));
                Assert.IsFalse(run.Output.Contains("was inspected without restore output"), run.Output);
                if (usePropsMerge) StringAssert.Contains(run.Output, "Using assets json file configured in property file:");
            }
        }

        [TestMethod]
        public void LockFileResolvesProjectReferencesWithoutRestoreWarning()
        {
            fixture.CreateLocalPackage();
            File.Delete(fixture.PathOf("A/project.json"));
            File.Delete(fixture.PathOf("B/project.json"));
            fixture.Write("A/A.csproj", """
                <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
                <ItemGroup><ProjectReference Include="../B/B.csproj" /></ItemGroup></Project>
                """);
            fixture.Write("B/B.csproj", """
                <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
                <ItemGroup><PackageReference Include="FilterTest.Dependency" Version="1.0.0" /></ItemGroup></Project>
                """);
            string filter = fixture.Filter("TeamA.slnf", "Full.sln", "A/A.csproj");
            var restore = fixture.RunDotnet("restore", filter, "--source", fixture.PathOf("feed"),
                "--packages", fixture.PathOf("packages"), "-p:NuGetAudit=false");
            Assert.AreEqual(0, restore.ExitCode, restore.Output);

            File.Copy(fixture.PathOf("A/obj/project.assets.json"), fixture.PathOf("A/project.lock.json"));
            File.Delete(fixture.PathOf("A/obj/project.assets.json"));
            File.Delete(fixture.PathOf("A/obj/A.csproj.nuget.g.props"));

            var run = fixture.Inspect(filter);

            Assert.AreEqual(0, run.ExitCode, run.Output);
            StringAssert.Contains(run.Output, "Using json lock:");
            Assert.IsFalse(run.Output.Contains("was inspected without restore output"), run.Output);
            var a = fixture.Result().Children.Single();
            Assert.IsTrue(a.Packages.Any(package => package.PackageId.Name == "B"), JsonConvert.SerializeObject(a));
            Assert.IsTrue(a.Packages.Any(package => package.PackageId.Name == "FilterTest.Dependency"), JsonConvert.SerializeObject(a));
        }
    }
}
