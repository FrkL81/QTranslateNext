using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Xml.Linq;

// QTranslateNext release builder (file-based .NET 10 app).
// Uso: dotnet run build_QtranslateNext.cs [--skip-tests] [--out <carpeta>] [--variant <all|self-contained|dotnet-single|dotnet-portable>]

var options = ParseArguments(args);
var root = FindRepositoryRoot();
var version = ReadVersion(root);
var outputRoot = ResolveOutputDirectory(root, options.Out ?? $"publish/releases/v{version}");

Console.WriteLine($"QTranslateNext release builder v{version}");
Console.WriteLine($"Repositorio: {root}");
Console.WriteLine($"Salida: {outputRoot}");
Console.WriteLine($"Variante: {options.Variant}");

CleanDirectory(outputRoot);

if (!options.SkipTests)
{
    RunDotnet(root, new[] { "test", "-c", "Release", "--nologo" }, "Ejecutando pruebasRelease");
}
else
{
    Console.WriteLine("==> Omitiendo pruebas (--skip-tests)");
}

var variants = SelectVariants(options.Variant);
var artifacts = new List<ArtifactRow>();

foreach (var variant in variants)
{
    var staging = Path.Combine(outputRoot, ".staging-" + variant.Id);
    var zipFileName = string.Format(variant.ZipFileNamePattern, version);
    var zipPath = Path.Combine(outputRoot, zipFileName);
    try
    {
        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, recursive: true);
        }

        Directory.CreateDirectory(staging);

        var publishArgs = new List<string>
        {
            "publish",
            Path.Combine(root, "src", "QTranslateNext.App", "QTranslateNext.App.csproj"),
            "-c", "Release",
            "-r", "win-x64",
            "-o", staging,
            "-p:DebugType=none",
            "-p:PublishTrimmed=false",
            $"-p:SelfContained={variant.SelfContained.ToString().ToLowerInvariant()}",
            $"-p:PublishSingleFile={variant.SingleFile.ToString().ToLowerInvariant()}"
        };

        if (variant.SingleFile)
        {
            publishArgs.Add("-p:IncludeNativeLibrariesForSelfExtract=true");
        }

        if (variant.Compression)
        {
            publishArgs.Add("-p:EnableCompressionInSingleFile=true");
        }
        else if (variant.SingleFile)
        {
            // .NET SDK rechaza comprimir un single-file framework-dependent (NETSDK1176).
            publishArgs.Add("-p:EnableCompressionInSingleFile=false");
        }

        RunDotnet(root, publishArgs, $"Publicando {variant.DisplayName}");

        foreach (var pdb in Directory.EnumerateFiles(staging, "*.pdb", SearchOption.AllDirectories).ToList())
        {
            File.Delete(pdb);
        }

        var exe = Path.Combine(staging, "QTranslateNext.App.exe");
        if (!File.Exists(exe))
        {
            throw new FileNotFoundException($"Falta el ejecutable esperado en {variant.DisplayName}", exe);
        }

        if (File.Exists(zipPath))
        {
            File.Delete(zipPath);
        }

        ZipFile.CreateFromDirectory(staging, zipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
        Console.WriteLine($"Empaquetado: {Path.GetFileName(zipPath)}");

        artifacts.Add(new ArtifactRow(variant.DisplayName, zipFileName, new FileInfo(zipPath).Length, ComputeSha256(zipPath)));
    }
    finally
    {
        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, recursive: true);
        }
    }
}

var sumsPath = Path.Combine(outputRoot, "SHA256SUMS.txt");
File.WriteAllText(
    sumsPath,
    string.Join('\n', artifacts.Select(a => $"{a.Sha256}  {a.FileName}")) + '\n');

Console.WriteLine();
Console.WriteLine($"{"Variante",-34} {"Bytes",14} {"MiB",10}  SHA256");
Console.WriteLine(new string('-', 130));
foreach (var artifact in artifacts)
{
    Console.WriteLine(
        $"{artifact.Variant,-34} {artifact.Bytes,14:N0} {artifact.Bytes / 1048576.0,10:F2}  {artifact.Sha256}");
}

Console.WriteLine();
Console.WriteLine("Resumen de integridad:");
Console.WriteLine(sumsPath);
foreach (var artifact in artifacts)
{
    Console.WriteLine($"{artifact.Sha256}  {artifact.FileName}");
}

return 0;

static BuildOptions ParseArguments(string[] args)
{
    var skipTests = false;
    string? output = null;
    var variant = VariantSelection.All;

    for (var i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--skip-tests":
                skipTests = true;
                break;
            case "--out":
                if (i + 1 >= args.Length)
                {
                    throw new ArgumentException("--out requiere una carpeta.");
                }

                output = args[++i];
                break;
            case "--variant":
                if (i + 1 >= args.Length)
                {
                    throw new ArgumentException("--variant requiere un valor.");
                }

                variant = args[++i].ToLowerInvariant() switch
                {
                    "all" => VariantSelection.All,
                    "self-contained" => VariantSelection.SelfContained,
                    "dotnet-single" => VariantSelection.DotnetSingle,
                    "dotnet-portable" => VariantSelection.DotnetPortable,
                    _ => throw new ArgumentException($"Variante desconocida: {args[i]}")
                };
                break;
            default:
                throw new ArgumentException($"Argumento desconocido: {args[i]}");
        }
    }

    return new BuildOptions(skipTests, output, variant);
}

static string FindRepositoryRoot()
{
    var current = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (current is not null)
    {
        if (File.Exists(Path.Combine(current.FullName, "QTranslateNext.slnx")) &&
            File.Exists(Path.Combine(current.FullName, "Directory.Build.props")))
        {
            return current.FullName;
        }

        current = current.Parent;
    }

    throw new DirectoryNotFoundException("No se encontró la raíz (QTranslateNext.slnx + Directory.Build.props).");
}

static string ReadVersion(string root)
{
    var props = Path.Combine(root, "Directory.Build.props");
    var document = XDocument.Load(props);
    var version = document.Root?.Element("PropertyGroup")?.Element("Version")?.Value;
    if (string.IsNullOrWhiteSpace(version))
    {
        throw new InvalidOperationException($"No se encontró <Version> en {props}");
    }

    return version.Trim();
}

static string ResolveOutputDirectory(string root, string configured)
{
    var full = Path.GetFullPath(Path.IsPathRooted(configured) ? configured : Path.Combine(root, configured));
    if (IsSameOrParent(full, root))
    {
        throw new InvalidOperationException($"La carpeta de salida no puede ser la raíz del repositorio ni una de sus carpetas padre: {full}");
    }

    return full;
}

static bool IsSameOrParent(string candidate, string path)
{
    var parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
    var child = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    return child.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
           child.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}

static void CleanDirectory(string path)
{
    if (Directory.Exists(path))
    {
        Directory.Delete(path, recursive: true);
    }

    Directory.CreateDirectory(path);
}

static void RunDotnet(string root, IEnumerable<string> arguments, string description)
{
    var args = arguments.ToList();
    Console.WriteLine();
    Console.WriteLine($"==> {description}");
    Console.WriteLine($"    dotnet {string.Join(' ', args)}");

    var start = new ProcessStartInfo("dotnet")
    {
        WorkingDirectory = root,
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true
    };

    foreach (var arg in args)
    {
        start.ArgumentList.Add(arg);
    }

    using var process = Process.Start(start) ?? throw new InvalidOperationException("No se pudo iniciar dotnet.");
    var stdout = process.StandardOutput.ReadToEndAsync();
    var stderr = process.StandardError.ReadToEndAsync();
    process.WaitForExit();

    var output = stdout.GetAwaiter().GetResult();
    var error = stderr.GetAwaiter().GetResult();

    if (!string.IsNullOrWhiteSpace(output))
    {
        Console.Write(output);
    }

    if (!string.IsNullOrWhiteSpace(error))
    {
        Console.Error.Write(error);
    }

    if (process.ExitCode != 0)
    {
        throw new InvalidOperationException($"Comando falló con código {process.ExitCode}: dotnet {string.Join(' ', args)}");
    }
}

static string ComputeSha256(string path)
{
    using var stream = File.OpenRead(path);
    return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
}

static IReadOnlyList<VariantSpec> SelectVariants(VariantSelection selection) => selection switch
{
    VariantSelection.All => new[]
    {
        VariantSpecs.SelfContained,
        VariantSpecs.DotnetSingle,
        VariantSpecs.DotnetPortable
    },
    VariantSelection.SelfContained => new[] { VariantSpecs.SelfContained },
    VariantSelection.DotnetSingle => new[] { VariantSpecs.DotnetSingle },
    VariantSelection.DotnetPortable => new[] { VariantSpecs.DotnetPortable },
    _ => throw new ArgumentOutOfRangeException(nameof(selection))
};

internal enum VariantSelection
{
    All,
    SelfContained,
    DotnetSingle,
    DotnetPortable
}

internal sealed record BuildOptions(bool SkipTests, string? Out, VariantSelection Variant);

internal sealed record ArtifactRow(string Variant, string FileName, long Bytes, string Sha256);

internal sealed record VariantSpec(
    string Id,
    string DisplayName,
    string ZipFileNamePattern,
    bool SelfContained,
    bool SingleFile,
    bool Compression);

internal static class VariantSpecs
{
    public static readonly VariantSpec SelfContained = new(
        "self-contained",
        "self-contained-singlefile",
        "QTranslateNext-v{0}-win-x64-self-contained-singlefile.zip",
        SelfContained: true,
        SingleFile: true,
        Compression: true);

    public static readonly VariantSpec DotnetSingle = new(
        "dotnet-single",
        "dotnet10-singlefile",
        "QTranslateNext-v{0}-win-x64-dotnet10-singlefile.zip",
        SelfContained: false,
        SingleFile: true,
        Compression: false);

    public static readonly VariantSpec DotnetPortable = new(
        "dotnet-portable",
        "dotnet10-portable",
        "QTranslateNext-v{0}-win-x64-dotnet10-portable.zip",
        SelfContained: false,
        SingleFile: false,
        Compression: false);
}
