using System.Reflection;
using FluentAssertions;

namespace Client.Service.Tests;

public class ProjectReferenceTests
{
    [Fact]
    public void ReferencedAssemblyCanBeLoaded()
    {
        var assembly = Assembly.Load("Client.Service");

        assembly.GetName().Name.Should().Be("Client.Service");
    }
}
