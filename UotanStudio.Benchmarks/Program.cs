using BenchmarkDotNet.Running;
using UotanStudio.Benchmarks.Performance;

if (args.Length > 0 && string.Equals(args[0], "--profile", StringComparison.Ordinal))
{
    return ProfileRunner.Run(args);
}

if (args.Length > 0 && string.Equals(args[0], "--image-run", StringComparison.Ordinal))
{
    return RealImageRunner.Run(args);
}

if (args.Length > 0 && string.Equals(args[0], "--fs-build", StringComparison.Ordinal))
{
    return FileSystemBuildRunner.Run(args);
}

if (args.Length > 0 && string.Equals(args[0], "--node-drag", StringComparison.Ordinal))
{
    return NodeDragRunner.Run(args);
}

BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
return 0;