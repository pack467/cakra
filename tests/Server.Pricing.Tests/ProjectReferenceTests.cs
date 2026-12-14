using System.Reflection;
using FluentAssertions;

namespace Server.Pricing.Tests;

public class ProjectReferenceTests
{
    [Fact]
    public void ReferencedAssemblyCanBeLoaded()
    {
        var assembly = Assembly.Load("Server.Pricing");

        assembly.GetName().Name.Should().Be("Server.Pricing");
    }
}
