using System.Reflection;
using FluentAssertions;

namespace Client.Shell.Tests;

public class ProjectReferenceTests
{
    [Fact]
    public void ReferencedAssemblyCanBeLoaded()
    {
        var assembly = Assembly.Load("Client.Shell");

        assembly.GetName().Name.Should().Be("Client.Shell");
    }
}
