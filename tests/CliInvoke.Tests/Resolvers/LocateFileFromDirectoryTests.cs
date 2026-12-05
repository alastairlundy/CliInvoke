namespace CliInvoke.Tests.Resolvers;

public class LocateFileFromDirectoryTests
{
    [Test]
    public async Task Resolve_InferredSubdirectory_ReturnsFileInSubdirectory()
    {
        // Exercises LocateFileFromDirectory's directory inference directly: a path rooted
        // under a temp directory is passed to the protected strategy without going through
        // ResolveFilePath, whose rooted branch would short-circuit before inference runs.
        string tempDir = Path.Combine(Path.GetTempPath(), $"cliinvoke-locdir-{Guid.NewGuid():N}");
        string subDir = Path.Combine(tempDir, "subdir");
        string testFile = Path.Combine(subDir, "test.txt");

        try
        {
            Directory.CreateDirectory(subDir);
            await File.WriteAllTextAsync(testFile, "test content").ConfigureAwait(true);

            DirectoryInferenceFilePathResolver resolver = new();

            FileInfo resolved = resolver.Resolve(testFile);

            await Assert.That(resolved.FullName).IsEqualTo(new FileInfo(testFile).FullName);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task Resolve_BareFilename_MissingFromCwd_ThrowsFileNotFoundException()
    {
        // A bare filename infers no directory (Path.GetDirectoryName returns ""), which
        // triggers the current-working-directory fallback; the file does not exist there,
        // so the strategy raises FileNotFoundException.
        string missingName = $"cliinvoke-missing-{Guid.NewGuid():N}.exe";

        DirectoryInferenceFilePathResolver resolver = new();

        await Assert.That(() => resolver.Resolve(missingName))
            .Throws<FileNotFoundException>();
    }
}
