namespace CliInvoke.Tests.Primitives;

public class ProcessConfigurationArgumentsListTests
{
    [Test]
    public async Task ArgumentList_CarriesMergedInitValues()
    {
        // Arrange & Act
        ProcessConfiguration config = new()
        {
            TargetFilePath = "foo.exe",
            ArgumentList = ["--verbose", "--output", "result.txt"],
        };

        // Assert
        await Assert.That(config.ArgumentList).Count().IsEqualTo(3);
        await Assert.That(config.ArgumentList[0]).IsEqualTo("--verbose");
        await Assert.That(config.ArgumentList[1]).IsEqualTo("--output");
        await Assert.That(config.ArgumentList[2]).IsEqualTo("result.txt");
    }

    [Test]
    public async Task ArgumentList_SnapshotsInput()
    {
        // Arrange
        List<string> args = ["--verbose", "--debug"];

        // Act
        ProcessConfiguration config = new()
        {
            TargetFilePath = "foo.exe",
            ArgumentList = args,
        };

        // Mutate original list
        args.Add("--extra");

        // Assert - configuration should not reflect the mutation
        await Assert.That(config.ArgumentList).Count().IsEqualTo(2);
    }

    [Test]
    public async Task ArgumentList_Null_ThrowsArgumentNullException()
    {
        // Arrange & Act & Assert
        await Assert.That(() => _ = new ProcessConfiguration()
        {
            TargetFilePath = "foo.exe",
            ArgumentList = null!,
        }).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task ArgumentList_NullEntry_ThrowsArgumentNullException()
    {
        // Arrange & Act & Assert
        await Assert.That(() => _ = new ProcessConfiguration()
        {
            TargetFilePath = "foo.exe",
            ArgumentList = ["--verbose", null!, "--debug"],
        }).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task ArgumentList_EmptyStringEntriesPreserved()
    {
        // Arrange & Act
        ProcessConfiguration config = new()
        {
            TargetFilePath = "foo.exe",
            ArgumentList = ["--verbose", "", "--debug"],
        };

        // Assert
        await Assert.That(config.ArgumentList).Count().IsEqualTo(3);
        await Assert.That(config.ArgumentList[1]).IsEmpty();
    }

    [Test]
    public async Task ArgumentList_SingleEmptyStringEntryPreserved()
    {
        // Arrange & Act — the old single-element special case rejected this value even
        // though empty-string entries are preserved in longer lists.
        ProcessConfiguration config = new()
        {
            TargetFilePath = "foo.exe",
            ArgumentList = [""],
        };

        // Assert
        await Assert.That(config.ArgumentList).Count().IsEqualTo(1);
        await Assert.That(config.ArgumentList[0]).IsEmpty();
    }

    [Test]
    public async Task ArgumentList_EmptyListStaysEmpty()
    {
        // Arrange & Act
        ProcessConfiguration config = new()
        {
            TargetFilePath = "foo.exe",
            ArgumentList = Array.Empty<string>(),
        };

        // Assert
        await Assert.That(config.ArgumentList).IsEmpty();
    }

    [Test]
    public async Task ArgumentList_DefaultIsEmpty()
    {
        // Arrange & Act
        ProcessConfiguration config = new()
        {
            TargetFilePath = "foo.exe",
        };

        // Assert
        await Assert.That(config.ArgumentList).IsEmpty();
    }

    [Test]
    public async Task Arguments_AndArgumentList_IndependentlyCoexist()
    {
        // Arrange & Act
        ProcessConfiguration config = new()
        {
            TargetFilePath = "foo.exe",
            Arguments = "--version",
            ArgumentList = ["--verbose", "--debug"],
        };

        // Assert
        await Assert.That(config.Arguments).IsEqualTo("--version");
        await Assert.That(config.ArgumentList).Count().IsEqualTo(2);
    }
}
