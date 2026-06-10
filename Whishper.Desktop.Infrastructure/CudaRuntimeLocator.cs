using Microsoft.Win32;
using System.Runtime.Versioning;

namespace Whishper.Desktop.Infrastructure;

public static class CudaRuntimeLocator
{
    private const string CuBlasDllName = "cublas64_12.dll";
    private const string CudaRegistryBasePath = @"SOFTWARE\NVIDIA Corporation\GPU Computing Toolkit\CUDA";

    public static IReadOnlyList<string> FindCuda12BinDirectories()
    {
        var candidates = new List<string>();

        AddPathCandidates(candidates);
        AddEnvironmentCandidates(candidates);
        AddRegistryCandidates(candidates);

        return candidates
            .Where(ContainsCuda12CuBlas)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static void AddPathCandidates(List<string> candidates)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            candidates.Add(directory.Trim());
        }
    }

    private static void AddEnvironmentCandidates(List<string> candidates)
    {
        AddCudaRoot(candidates, Environment.GetEnvironmentVariable("CUDA_PATH"));

        foreach (var key in Environment.GetEnvironmentVariables().Keys.OfType<string>())
        {
            if (!key.StartsWith("CUDA_PATH_V12", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            AddCudaRoot(candidates, Environment.GetEnvironmentVariable(key));
        }
    }

    private static void AddRegistryCandidates(List<string> candidates)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        AddRegistryCandidates(candidates, RegistryView.Registry64);
        AddRegistryCandidates(candidates, RegistryView.Registry32);
    }

    [SupportedOSPlatform("windows")]
    private static void AddRegistryCandidates(List<string> candidates, RegistryView view)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var cudaKey = baseKey.OpenSubKey(CudaRegistryBasePath);
            if (cudaKey is null)
            {
                return;
            }

            foreach (var versionName in cudaKey.GetSubKeyNames())
            {
                if (!versionName.StartsWith("v12.", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                using var versionKey = cudaKey.OpenSubKey(versionName);
                AddCudaRoot(candidates, versionKey?.GetValue("InstallDir") as string);
            }
        }
        catch
        {
            // Registry access can be blocked by policy; PATH/env-var probing still works.
        }
    }

    private static void AddCudaRoot(List<string> candidates, string? root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        candidates.Add(Path.Combine(root.Trim(), "bin"));
    }

    private static bool ContainsCuda12CuBlas(string directory)
    {
        try
        {
            return File.Exists(Path.Combine(directory, CuBlasDllName));
        }
        catch
        {
            return false;
        }
    }
}
