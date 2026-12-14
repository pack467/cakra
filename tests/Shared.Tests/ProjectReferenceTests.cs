using System.Reflection;
using FluentAssertions;

namespace Billing.Tests.SharedProject;

public class ProjectReferenceTests
{
    [Fact]
    public void ReferencedAssemblyCanBeLoaded()
    {
        var assembly = Assembly.Load("Shared");

        assembly.GetName().Name.Should().Be("Shared");
    }
}
