namespace CliInvoke.Tests.Resolvers;

internal sealed class DirectoryInferenceFilePathResolver : FilePathResolver
{
    public FileInfo Resolve(string filePathToResolve)
        => LocateFileFromDirectory(filePathToResolve);
}
