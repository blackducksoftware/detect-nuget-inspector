using System.Text;
using Blackduck.Detect.Nuget.Inspector.Inspection.Util;

namespace detect_nuget_inspector_tests.Inspection.Util
{
    [TestClass]
    public class InspectorUtilTests
    {
        // Binary content like a compiled assembly: PE header, NUL bytes and the AssemblyFileVersionAttribute metadata name.
        private static readonly byte[] CompiledAssemblyInfoContent =
            Encoding.ASCII.GetBytes("MZ\0\0\u0003\0\0\0(\0p1\0p2\0AssemblyFileVersionAttribute\0mscorlib\0)\0");

        [DataTestMethod]
        [DataRow("Bizagi.Fake.AssemblyInfo.dll")]
        [DataRow("Bizagi.Fake.AssemblyInfo.pdb")]
        public void GetProjectAssemblyVersionIgnoresCompiledAssemblyInfoFiles(string compiledFileName)
        {
            string projectDirectory = CreateTempDirectory();
            try
            {
                WriteFile(projectDirectory, Path.Combine("bin", "Debug", compiledFileName), CompiledAssemblyInfoContent);

                string? version = InspectorUtil.GetProjectAssemblyVersion(projectDirectory);

                Assert.IsNull(version);
            }
            finally
            {
                Directory.Delete(projectDirectory, true);
            }
        }

        [TestMethod]
        public void GetProjectAssemblyVersionReadsSourceAssemblyInfoNextToCompiledFile()
        {
            string projectDirectory = CreateTempDirectory();
            try
            {
                WriteFile(projectDirectory, Path.Combine("bin", "Debug", "Bizagi.Fake.AssemblyInfo.dll"), CompiledAssemblyInfoContent);
                WriteFile(projectDirectory, Path.Combine("Properties", "AssemblyInfo.cs"),
                    Encoding.UTF8.GetBytes("[assembly: AssemblyFileVersion(\"1.2.3.4\")]"));

                string? version = InspectorUtil.GetProjectAssemblyVersion(projectDirectory);

                Assert.AreEqual("1.2.3.4", version);
            }
            finally
            {
                Directory.Delete(projectDirectory, true);
            }
        }

        private static string CreateTempDirectory()
        {
            string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            Directory.CreateDirectory(directory);
            return directory;
        }

        private static void WriteFile(string projectDirectory, string relativePath, byte[] content)
        {
            string path = Path.Combine(projectDirectory, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, content);
        }
    }
}
