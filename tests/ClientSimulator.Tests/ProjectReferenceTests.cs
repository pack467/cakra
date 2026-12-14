using System.Reflection;
using FluentAssertions;

namespace ClientSimulator.Tests;

public class ProjectReferenceTests
{
    [Fact]
    public void ReferencedAssemblyCanBeLoaded()
    {
        var assembly = Assembly.Load("ClientSimulator");

        assembly.GetName().Name.Should().Be("ClientSimulator");
    }
}
