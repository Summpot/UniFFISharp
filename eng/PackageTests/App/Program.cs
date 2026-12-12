using System;

if (Bindings.Uni() != 42 || Bindings.Bolt() != 42)
    throw new InvalidOperationException("Unexpected result from the packaged bindings.");
Console.WriteLine($"Both packaged bindings passed on {Environment.Version}.");
