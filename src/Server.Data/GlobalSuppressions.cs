using System.Diagnostics.CodeAnalysis;

[assembly: SuppressMessage("Design", "CA1062:Validate arguments of public methods",
    Justification = "EF Core generated migration Up/Down methods accept a non-null MigrationBuilder.",
    Scope = "namespaceanddescendants", Target = "~N:Server.Data.Migrations")]
[assembly: SuppressMessage("Performance", "CA1861:Avoid constant arrays as arguments",
    Justification = "EF Core generated migrations emit inline column arrays for composite indexes.",
    Scope = "namespaceanddescendants", Target = "~N:Server.Data.Migrations")]
