using System.Reflection;
using FluentAssertions;

namespace Server.Api.Tests;

public class ProjectReferenceTests
{
    [Fact]
    public void ReferencedAssemblyCanBeLoaded()
    {
        var assembly = Assembly.Load("Server.Api");

        assembly.GetName().Name.Should().Be("Server.Api");
    }
}
