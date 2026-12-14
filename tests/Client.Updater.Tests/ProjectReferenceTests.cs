using System.Reflection;
using FluentAssertions;

namespace Client.Updater.Tests;

public class ProjectReferenceTests
{
    [Fact]
    public void ReferencedAssemblyCanBeLoaded()
    {
        var assembly = Assembly.Load("Client.Updater");

        assembly.GetName().Name.Should().Be("Client.Updater");
    }
}
