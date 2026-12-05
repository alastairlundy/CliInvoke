using System.Linq;
using System.Reflection;

namespace CliInvoke.Tests.Primitives;

/// <summary>
///     Asserts the stdin obsolescence annotations (D009, ADR 0004): the superseded
///     <c>StandardInput</c> members carry <c>[Obsolete]</c> with the CLIINV0001 diagnostic id and a
///     migration message pointing at <c>PipeSource.FromStream</c>. The assertions read the
///     attributes by reflection, so this test never uses the obsolete members and stays
///     warning-free.
/// </summary>
public class ProcessConfigurationObsolescenceTests
{
    private const string ExpectedDiagnosticId = "CLIINV0001";

    private static ObsoleteAttribute? GetObsoleteAttribute(MemberInfo member) =>
        member.GetCustomAttributes(inherit: false)
            .OfType<ObsoleteAttribute>()
            .FirstOrDefault();

    [Test]
    public async Task ProcessConfiguration_StandardInput_IsObsolete()
    {
        // Arrange
        PropertyInfo property = typeof(ProcessConfiguration).GetProperty("StandardInput")!;

        // Act
        ObsoleteAttribute? attribute = GetObsoleteAttribute(property);

        // Assert
        await Assert.That(attribute).IsNotNull();
        await Assert.That(attribute!.DiagnosticId).IsEqualTo(ExpectedDiagnosticId);
        await Assert.That(attribute.Message).Contains("PipeSource.FromStream");
        await Assert.That(attribute.Message).Contains("4.0");
    }

    [Test]
    public async Task IProcessConfigurationBuilder_SetStandardInputPipe_IsObsolete()
    {
        // Arrange
        MethodInfo method = typeof(IProcessConfigurationBuilder).GetMethod("SetStandardInputPipe")!;

        // Act
        ObsoleteAttribute? attribute = GetObsoleteAttribute(method);

        // Assert
        await Assert.That(attribute).IsNotNull();
        await Assert.That(attribute!.DiagnosticId).IsEqualTo(ExpectedDiagnosticId);
        await Assert.That(attribute.Message).Contains("PipeSource.FromStream");
        await Assert.That(attribute.Message).Contains("4.0");
    }

    [Test]
    public async Task ProcessConfigurationBuilder_SetStandardInputPipe_IsObsolete()
    {
        // Arrange
        MethodInfo method = typeof(ProcessConfigurationBuilder).GetMethod("SetStandardInputPipe")!;

        // Act
        ObsoleteAttribute? attribute = GetObsoleteAttribute(method);

        // Assert
        await Assert.That(attribute).IsNotNull();
        await Assert.That(attribute!.DiagnosticId).IsEqualTo(ExpectedDiagnosticId);
        await Assert.That(attribute.Message).Contains("PipeSource.FromStream");
        await Assert.That(attribute.Message).Contains("4.0");
    }
}
