using System.Reflection;
using FluentAssertions;

namespace Server.Core.Tests;

public class ProjectReferenceTests
{
    [Fact]
    public void ReferencedAssemblyCanBeLoaded()
    {
        var assembly = Assembly.Load("Server.Core");

        assembly.GetName().Name.Should().Be("Server.Core");
    }
}
