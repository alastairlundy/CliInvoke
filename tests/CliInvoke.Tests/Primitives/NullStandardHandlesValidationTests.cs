/*
    CliInvoke.Tests
    Copyright (C) 2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#if NET11_0
namespace CliInvoke.Tests.Primitives;

/// <summary>
///     Checks that the net11.0 null-handle option rejects contradictory configurations at
///     construction and that leaving it off keeps the earlier behavior.
/// </summary>
public class NullStandardHandlesValidationTests
{
    [Test]
    public async Task Default_NullStandardHandles_IsFalse()
    {
        ProcessConfiguration configuration = new()
        {
            TargetFilePath = "foo.exe",
        };

        await Assert.That(configuration.NullStandardHandles).IsFalse();
    }

    [Test]
    public async Task LegalNullHandleConfiguration_Constructs()
    {
        ProcessConfiguration configuration = new()
        {
            TargetFilePath = "foo.exe",
            NullStandardHandles = true,
        };

        await Assert.That(configuration.NullStandardHandles).IsTrue();
        await Assert.That(configuration.OutputRedirection).IsFalse();
        await Assert.That(configuration.RedirectStandardInput).IsFalse();
        await Assert.That(configuration.UseShellExecution).IsFalse();
    }

    [Test]
    public async Task NullStandardHandles_WithOutputRedirection_Throws()
    {
        await Assert.That(() =>
        {
            ProcessConfiguration _ = new()
            {
                TargetFilePath = "foo.exe",
                NullStandardHandles = true,
                OutputRedirection = true,
            };
        }).Throws<ArgumentException>();
    }

    [Test]
    public async Task NullStandardHandles_WithRedirectStandardInput_Throws()
    {
        await Assert.That(() =>
        {
            ProcessConfiguration _ = new()
            {
                TargetFilePath = "foo.exe",
                NullStandardHandles = true,
                RedirectStandardInput = true,
            };
        }).Throws<ArgumentException>();
    }

    [Test]
    public async Task NullStandardHandles_WithSuppliedStandardInput_Throws()
    {
        using StreamWriter writer = new(new MemoryStream());

        await Assert.That(() =>
        {
            ProcessConfiguration _ = new()
            {
                TargetFilePath = "foo.exe",
                NullStandardHandles = true,
                StandardInput = writer,
            };
        }).Throws<ArgumentException>();
    }

    [Test]
    public async Task NullStandardHandles_WithUseShellExecution_Throws()
    {
        await Assert.That(() =>
        {
            ProcessConfiguration _ = new()
            {
                TargetFilePath = "foo.exe",
                NullStandardHandles = true,
                UseShellExecution = true,
            };
        }).Throws<ArgumentException>();
    }

    [Test]
    public async Task Contradiction_WhenNullStandardHandlesIsSetLast_StillThrows()
    {
        await Assert.That(() =>
        {
            ProcessConfiguration _ = new()
            {
                TargetFilePath = "foo.exe",
                OutputRedirection = true,
                NullStandardHandles = true,
            };
        }).Throws<ArgumentException>();
    }

    [Test]
    public async Task DefaultFalse_AllowsPreviouslyValidCombinations()
    {
        using StreamWriter writer = new(new MemoryStream());

        ProcessConfiguration configuration = new()
        {
            TargetFilePath = "foo.exe",
            OutputRedirection = true,
            RedirectStandardInput = true,
            StandardInput = writer,
            UseShellExecution = true,
        };

        await Assert.That(configuration.NullStandardHandles).IsFalse();
        await Assert.That(configuration.OutputRedirection).IsTrue();
        await Assert.That(configuration.RedirectStandardInput).IsTrue();
        await Assert.That(configuration.UseShellExecution).IsTrue();
    }
}
#endif
