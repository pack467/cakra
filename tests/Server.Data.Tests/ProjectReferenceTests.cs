using System.Reflection;
using FluentAssertions;

namespace Server.Data.Tests;

public class ProjectReferenceTests
{
    [Fact]
    public void ReferencedAssemblyCanBeLoaded()
    {
        var assembly = Assembly.Load("Server.Data");

        assembly.GetName().Name.Should().Be("Server.Data");
    }
}
