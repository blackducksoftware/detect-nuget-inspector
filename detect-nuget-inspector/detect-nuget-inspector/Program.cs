using Microsoft.Build.Locator;
using Blackduck.Detect.Nuget.Inspector.Configuration;
using Blackduck.Detect.Nuget.Inspector.Inspection;
using Blackduck.Detect.Nuget.Inspector.Inspection.Util;
using System.Diagnostics;
using System.Reflection;

class Program
{
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyLoad += (sender, eventArgs) =>
        {
            Assembly assembly = eventArgs.LoadedAssembly;
            if (assembly.GetName().Name == "Microsoft.Build")
            {
                string? version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                Trace.WriteLine($"DEBUG: MSBuild loaded: {assembly.Location} (Version: {version ?? assembly.GetName().Version?.ToString()})");
            }
        };

        try
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            Console.WriteLine($"Running NuGet Inspector version: {version}");
            Console.WriteLine("Registering MSBuild defaults.");
            VisualStudioInstance registeredInstance = MSBuildLocator.RegisterDefaults();
            Console.WriteLine("MSBuild registered: " + registeredInstance.MSBuildPath + " (Version: " + registeredInstance.Version + ")");
        }
        catch (Exception e)
        {
            Console.WriteLine("Failed to register defaults.");
            Console.Write(e);
        }

        int exitCode = 0;
        bool ignoreFailure = false;

        var options = OptionParser.ParseOptions(args);

        if (options.Success && options.Options != null)
        {
            ignoreFailure = options.Options.IgnoreFailure;

            try
            {
                var execution = InspectorExecutor.ExecuteInspectors(options.Options);

                if (execution.ExitCode != 0)
                {
                    exitCode = execution.ExitCode;
                }
            }
            catch (SolutionFilterException ex)
            {
                Console.WriteLine("Error: " + ex.Message);
                // An invalid explicit scan scope must fail even when inspection failures are ignored.
                ignoreFailure = false;
                exitCode = 1;
            }
        }
        else
        {
            exitCode = options.ExitCode;
        }

        if (ignoreFailure)
        {
            Console.WriteLine("Desired exit code was ignored: " + exitCode.ToString());
            Environment.Exit(0);
        }
        else
        {
            Environment.Exit(exitCode);
        }
    }
}