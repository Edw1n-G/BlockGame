namespace EdwinCraft.Tests;

/// <summary>
/// Tests that change something the whole process shares (the language, the wrap-around world, the mods in use) and so
/// never run beside other tests. A test that only needs an engine, a world or settings creates its own instead.
/// </summary>
[CollectionDefinition("ProcessWide", DisableParallelization = true)]
public class ProcessWideCollection;
