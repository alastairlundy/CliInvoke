using System.Linq;
using System.Runtime.Versioning;
using CliInvoke.Core.Factories;
using CliInvoke.Core.Processes;
using CliInvoke.Factories;
using CliInvoke.Tests.Internal.Constants;

namespace CliInvoke.Tests.Resolvers;

public class FilePathResolverTests
{
    public static IExternalProcessFactory CreateExternalProcessFactory()
        => new ExternalProcessFactory();
    
    public static IFilePathResolver CreateFileResolver()
        => new FilePathResolver();

    [Test]
    public async Task Resolve_Dotnet_PathEnv_Executable()
    {
        string executable = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";

        IFilePathResolver filePathResolver = CreateFileResolver();
        IExternalProcessFactory externalProcessFactory = CreateExternalProcessFactory();

        FileInfo actual = filePathResolver.ResolveFilePath(executable);

        FileInfo expected;

        if (OperatingSystem.IsWindows())
        {
            string? winExpected = Environment.GetEnvironmentVariable("DOTNET_ROOT");

            if (winExpected is not null)
            {
                expected = new FileInfo(Path.Combine(winExpected, "dotnet.exe"));
            }
            else
            {
                ProcessConfiguration configuration = new ProcessConfiguration("where", "dotnet.exe");

                IProcessInvoker processInvoker = new ProcessInvoker(externalProcessFactory);

                BufferedProcessResult task = await processInvoker.ExecuteBufferedAsync(configuration,
                    cancellationToken: CancellationToken.None).ConfigureAwait(true);

                expected = new FileInfo(task.StandardOutput.Split(Environment.NewLine).First());
            }
        }
        else
        {
            ProcessConfiguration configuration = new ProcessConfiguration("which", "dotnet");

            IProcessInvoker processInvoker = new ProcessInvoker(externalProcessFactory);

            BufferedProcessResult task = await processInvoker.ExecuteBufferedAsync(configuration,
                cancellationToken: CancellationToken.None).ConfigureAwait(true);

            string resolvedPath = task.StandardOutput.Trim().Split(Environment.NewLine).First();
            expected = new FileInfo(resolvedPath);
        }

        await Assert.That(actual.FullName).IsEqualTo(expected.FullName);
    }

    [Test]
    public async Task Resolve_CrossPlatform_PathEnv_Executable()
    {
        string executableName = ProcessTestHelper.GetTargetFilePath();

        // Deriving the unix expectation from the system's own `which` lookup keeps the
        // assertion portable: echo lives at /usr/bin/echo, /bin/echo, or another PATH
        // location depending on the OS and image, and the resolver must agree with the
        // shell rather than with a hardcoded path.
        IFilePathResolver filePathResolver = CreateFileResolver();

        FileInfo actual = filePathResolver.ResolveFilePath(executableName);

        if (OperatingSystem.IsWindows())
        {
            await Assert.That(actual.FullName).IsEqualTo(TargetFilePaths.CmdFilePath);
        }
        else
        {
            IExternalProcessFactory externalProcessFactory = CreateExternalProcessFactory();

            ProcessConfiguration configuration = new ProcessConfiguration("which", executableName);

            IProcessInvoker processInvoker = new ProcessInvoker(externalProcessFactory);

            BufferedProcessResult task = await processInvoker.ExecuteBufferedAsync(configuration,
                cancellationToken: CancellationToken.None).ConfigureAwait(true);

            string expectedPath = task.StandardOutput.Trim().Split(Environment.NewLine).First();

            await Assert.That(actual.FullName).IsEqualTo(expectedPath);
        }
    }

    [Test]
    [SupportedOSPlatform("linux")]
    [SupportedOSPlatform("macos")]
    [SupportedOSPlatform("freebsd")]
    public async Task Resolve_RelativeSubdirectory_Unix()
    {
        // Regression test: relative subdirectory resolution should work on Unix
        // by comparing f.Name against fileName using Ordinal comparison.
        IFilePathResolver filePathResolver = CreateFileResolver();

        // Create a temporary directory with a file in a subdirectory
        string tempDir = Path.Combine(Path.GetTempPath(), $"cliinvoke-resolver-test-{Guid.NewGuid():N}");
        string subDir = Path.Combine(tempDir, "subdir");
        string testFile = Path.Combine(subDir, "test.txt");

        try
        {
            Directory.CreateDirectory(subDir);
            await File.WriteAllTextAsync(testFile, "test content").ConfigureAwait(true);

            // Resolve using relative subdirectory path
            string relativePath = Path.Combine("subdir", "test.txt");
            FileInfo resolved = filePathResolver.ResolveFilePath(Path.Combine(tempDir, relativePath));

            await Assert.That(resolved.FullName).IsEqualTo(testFile);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task ResolveFilePath_MissingRelativeDirectory_ThrowsFileNotFoundException()
    {
        // The relative path names a directory that does not exist. The directory
        // fallback must convert DirectoryNotFoundException to the
        // FileNotFoundException documented on ResolveFilePath.
        string relativePath = Path.Combine(
            $"cliinvoke-no-dir-{Guid.NewGuid():N}", "tool.exe");

        IFilePathResolver resolver = CreateFileResolver();

        await Assert.That(() => resolver.ResolveFilePath(relativePath))
            .Throws<FileNotFoundException>();
    }

    [Test]
    public async Task TryResolveFilePath_MissingRelativeDirectory_ReturnsFalse()
    {
        string relativePath = Path.Combine(
            $"cliinvoke-no-dir-{Guid.NewGuid():N}", "tool.exe");

        IFilePathResolver resolver = CreateFileResolver();

        bool result = resolver.TryResolveFilePath(relativePath, out FileInfo? resolved);

        await Assert.That(result).IsFalse();
        await Assert.That(resolved).IsNull();
    }

    [Test]
    public async Task ResolveFilePath_WithBaseDirectory_FindsBareNameInBaseDirectory()
    {
        // The target name is unique, so no PATH entry can resolve it. Only the
        // fallback with the supplied base directory can find the file.
        string directory = Path.Combine(
            Path.GetTempPath(), $"cliinvoke-basedir-{Guid.NewGuid():N}");
        string toolName = $"cliinvoke-tool-{Guid.NewGuid():N}.exe";
        string toolPath = Path.Combine(directory, toolName);

        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(toolPath, "tool").ConfigureAwait(true);

            IFilePathResolver resolver = CreateFileResolver();

            FileInfo resolved = resolver.ResolveFilePath(toolName, directory);

            await Assert.That(resolved.FullName).IsEqualTo(new FileInfo(toolPath).FullName);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task ResolveFilePath_WithBaseDirectory_PathEntryStillWins()
    {
        string pathDirectory = Path.Combine(
            Path.GetTempPath(), $"cliinvoke-pathdir-{Guid.NewGuid():N}");
        string baseDirectory = Path.Combine(
            Path.GetTempPath(), $"cliinvoke-basedir-{Guid.NewGuid():N}");
        string toolName = $"cliinvoke-tool-{Guid.NewGuid():N}.exe";
        string pathTool = Path.Combine(pathDirectory, toolName);
        string baseTool = Path.Combine(baseDirectory, toolName);

        try
        {
            Directory.CreateDirectory(pathDirectory);
            Directory.CreateDirectory(baseDirectory);
            await File.WriteAllTextAsync(pathTool, "path").ConfigureAwait(true);
            await File.WriteAllTextAsync(baseTool, "base").ConfigureAwait(true);

            // Overriding EnumeratePathDirectories keeps this test independent of the
            // machine's PATH. The expected result is the PATH directory's file.
            FixedPathFilePathResolver resolver = new(pathDirectory);

            FileInfo resolved = resolver.ResolveFilePath(toolName, baseDirectory);

            await Assert.That(resolved.FullName).IsEqualTo(new FileInfo(pathTool).FullName);
        }
        finally
        {
            if (Directory.Exists(pathDirectory))
                Directory.Delete(pathDirectory, recursive: true);

            if (Directory.Exists(baseDirectory))
                Directory.Delete(baseDirectory, recursive: true);
        }
    }

    [Test]
    public async Task CreateExternalProcess_PassesWorkingDirectoryToResolver()
    {
        string directory = Path.Combine(
            Path.GetTempPath(), $"cliinvoke-workdir-{Guid.NewGuid():N}");
        string toolName = $"cliinvoke-tool-{Guid.NewGuid():N}.exe";
        string toolPath = Path.Combine(directory, toolName);

        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(toolPath, "tool").ConfigureAwait(true);

            RecordingFilePathResolver resolver = new();
            IExternalProcessFactory factory = new ExternalProcessFactory(resolver);

            ProcessConfiguration configuration = new ProcessConfiguration(toolName)
            {
                WorkingDirectoryPath = directory,
            };

            using IExternalProcess process = factory.CreateExternalProcess(configuration);

            await Assert.That(process).IsNotNull();
            await Assert.That(resolver.LastBaseDirectory).IsEqualTo(directory);
            await Assert.That(resolver.LastResolvedPath?.FullName)
                .IsEqualTo(new FileInfo(toolPath).FullName);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class FixedPathFilePathResolver : FilePathResolver
    {
        private readonly string _pathDirectory;

        public FixedPathFilePathResolver(string pathDirectory)
        {
            _pathDirectory = pathDirectory;
        }

        protected override IEnumerable<string>? EnumeratePathDirectories() => [_pathDirectory];
    }

    private sealed class RecordingFilePathResolver : IFilePathResolver
    {
        private readonly FilePathResolver _inner = new();

        public string? LastBaseDirectory { get; private set; }

        public FileInfo? LastResolvedPath { get; private set; }

        public FileInfo ResolveFilePath(string filePathToResolve)
            => ResolveFilePath(filePathToResolve, null);

        public FileInfo ResolveFilePath(string filePathToResolve, string? baseDirectory)
        {
            LastBaseDirectory = baseDirectory;
            LastResolvedPath = _inner.ResolveFilePath(filePathToResolve, baseDirectory);
            return LastResolvedPath;
        }

        public bool TryResolveFilePath(string filePathToResolve, out FileInfo? resolvedFilePath)
            => _inner.TryResolveFilePath(filePathToResolve, out resolvedFilePath);
    }
}
