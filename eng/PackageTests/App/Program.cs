using System;

if (Bindings.Uni() != 42 || Bindings.Bolt() != 42)
    throw new InvalidOperationException("Unexpected result from the packaged bindings.");
Bindings.CheckTaggedUnions();
Console.WriteLine($"Both packaged bindings and tagged unions passed on {Environment.Version}.");
