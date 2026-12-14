using System.Diagnostics.CodeAnalysis;

[assembly: SuppressMessage("Naming", "CA1716:Identifiers should not match keywords",
    Justification = "The shared contract defines this namespace.", Scope = "namespace", Target = "~N:Shared")]
[assembly: SuppressMessage("Naming", "CA1716:Identifiers should not match keywords",
    Justification = "The protocol defines this namespace.", Scope = "namespace", Target = "~N:Shared.Protocol")]
