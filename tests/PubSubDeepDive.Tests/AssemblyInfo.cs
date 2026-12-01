using Xunit;

// The demo apps write to Console.Out, which the tests capture. Console.Out is process wide,
// so the tests must not run in parallel.
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]
