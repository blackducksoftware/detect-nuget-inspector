using Blackduck.Detect.Nuget.Inspector.Inspection.Inspectors;
using System.Text.Json;
using System.Xml;

namespace Blackduck.Detect.Nuget.Inspector.Inspection.Util
{
    class SolutionFilter
    {
        public string FilterPath { get; }
        public string SolutionPath { get; }
        public List<ProjectFile> Projects { get; }
        public HashSet<string> SelectedProjectPaths { get; }

        private SolutionFilter(string filterPath, string solutionPath, List<ProjectFile> projects, HashSet<string> selectedProjectPaths)
        {
            FilterPath = filterPath;
            SolutionPath = solutionPath;
            Projects = projects;
            SelectedProjectPaths = selectedProjectPaths;
        }

        public static SolutionFilter Load(string filterPath)
        {
            try
            {
                filterPath = ResolvePath(Directory.GetCurrentDirectory(), filterPath);
                using var document = JsonDocument.Parse(File.ReadAllText(filterPath), new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip
                });
                if (document.RootElement.ValueKind != JsonValueKind.Object
                    || !document.RootElement.TryGetProperty("solution", out var solution) || solution.ValueKind != JsonValueKind.Object
                    || !solution.TryGetProperty("path", out var path) || path.ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(path.GetString()))
                {
                    throw new SolutionFilterException($"Solution filter '{filterPath}' has no valid solution.path. Set it to the solution path relative to the filter file.");
                }

                // The solution path is filter-relative; the project paths are solution-relative.
                string solutionPath = ResolvePath(Path.GetDirectoryName(filterPath)!, path.GetString()!);
                if (!File.Exists(solutionPath))
                {
                    throw new SolutionFilterException($"Solution '{solutionPath}' referenced by filter '{filterPath}' does not exist. Correct solution.path or restore the missing solution file.");
                }
                if (!Path.GetExtension(solutionPath).Equals(".sln", StringComparison.OrdinalIgnoreCase)
                    && !Path.GetExtension(solutionPath).Equals(".slnx", StringComparison.OrdinalIgnoreCase))
                {
                    throw new SolutionFilterException($"Solution filter '{filterPath}' references unsupported solution '{solutionPath}'. Set solution.path to a .sln or .slnx file.");
                }
                if (!solution.TryGetProperty("projects", out var selectedProjects) || selectedProjects.ValueKind != JsonValueKind.Array)
                {
                    throw new SolutionFilterException($"Solution filter '{filterPath}' has no valid solution.projects array. Provide project paths relative to '{solutionPath}', or [] for an empty scan.");
                }

                var projects = SolutionInspector.FindProjectFilesFromSolutionFile(solutionPath);
                string solutionDirectory = Path.GetDirectoryName(solutionPath)!;
                var solutionProjects = projects.Where(project => !IsNonProjectEntry(project))
                    .ToLookup(project => ResolvePath(solutionDirectory, project.Path), StringComparer.OrdinalIgnoreCase);
                var selectedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var selectedProject in selectedProjects.EnumerateArray())
                {
                    if (selectedProject.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(selectedProject.GetString()))
                    {
                        throw new SolutionFilterException($"Solution filter '{filterPath}' contains an invalid project path. Use non-empty project paths relative to '{solutionPath}'.");
                    }
                    string selectedPath = ResolvePath(solutionDirectory, selectedProject.GetString()!);
                    var project = solutionProjects[selectedPath].FirstOrDefault();
                    if (project == null)
                    {
                        throw new SolutionFilterException($"Project '{selectedPath}' listed in filter '{filterPath}' is not in solution '{solutionPath}'. Correct the filter or add the project to the solution.");
                    }
                    string projectPath = ResolvePath(solutionDirectory, project.Path);
                    if (!File.Exists(projectPath))
                    {
                        throw new SolutionFilterException($"Project '{projectPath}' listed in filter '{filterPath}' does not exist. Restore the project file or remove it from the filter.");
                    }
                    selectedPaths.Add(projectPath);
                }

                Console.WriteLine($"Using solution filter '{filterPath}' with solution '{solutionPath}': {selectedPaths.Count} selected project(s) [{string.Join(", ", selectedPaths)}].");
                return new SolutionFilter(filterPath, solutionPath, projects, selectedPaths);
            }
            catch (Exception ex) when (ex is JsonException || ex is IOException || ex is UnauthorizedAccessException
                || ex is ArgumentException || ex is XmlException)
            {
                throw new SolutionFilterException($"Cannot read solution filter '{filterPath}' or its referenced solution: {ex.Message} Check the JSON, paths and file permissions.");
            }
        }

        public bool Includes(string projectPath)
        {
            return SelectedProjectPaths.Contains(ResolvePath(Path.GetDirectoryName(SolutionPath)!, projectPath));
        }

        public static bool IsNonProjectEntry(ProjectFile project)
        {
            return string.Equals(project.TypeGUID, "{2150E333-8FDC-42A3-9474-1A3956D46DE8}", StringComparison.OrdinalIgnoreCase)
                || string.Equals(Path.GetFileName(PathUtil.Sanitize(project.Path)), "Directory.Packages.props", StringComparison.OrdinalIgnoreCase);
        }

        internal static string ResolvePath(string directory, string path)
        {
            return Path.GetFullPath(Path.Combine(directory, PathUtil.Sanitize(path)));
        }
    }

    class SolutionFilterException : Exception
    {
        public SolutionFilterException(string message) : base(message) { }
    }
}
