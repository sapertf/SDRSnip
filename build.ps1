# SPDX-License-Identifier: GPL-3.0-only OR LicenseRef-SDRSnip-Commercial
# Build from local sources and Windows reference assemblies only.
# Requires 64-bit PowerShell 7 on Windows 11 x64.
#Requires -Version 7.0
$ErrorActionPreference = "Stop"
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw "Use 64-bit PowerShell 7 on Windows." }
$compiler = @("$PSHOME\Microsoft.CodeAnalysis.dll", "$PSHOME\Microsoft.CodeAnalysis.CSharp.dll")
$refs = @(Get-ChildItem "$PSHOME\ref\*.dll" | Select-Object -ExpandProperty FullName) + $compiler
if (!("SnipBuild" -as [type])) {
    Add-Type -CompilerOptions "/nowarn:1701,1702" -ReferencedAssemblies $refs -TypeDefinition @'
using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

public static class SnipBuild {
    public static byte[] Compile(string root) {
        string os = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string fw = Path.Combine(os, @"Microsoft.NET\Framework64\v4.0.30319");
        string md = Path.Combine(os, @"System32\WinMetadata");
        string[] libs = { "mscorlib", "System", "System.Core", "System.Xml", "System.Drawing",
            "System.Windows.Forms", "Microsoft.CSharp", "System.Runtime", "System.Runtime.WindowsRuntime",
            "System.Runtime.InteropServices.WindowsRuntime" };
        var refs = libs.Select(name => Path.Combine(fw, name + ".dll"))
            .Concat(new[] {"Windows.Foundation", "Windows.UI", "Windows.Data"}
            .Select(name => Path.Combine(md, name + ".winmd")))
            .Select(path => MetadataReference.CreateFromFile(path));
        var source = File.ReadAllText(Path.Combine(root, "src", "SDRSnip.cs")).Replace("\r\n","\n");
        var tree = CSharpSyntaxTree.ParseText(source, path: "SDRSnip.cs");
        var options = new CSharpCompilationOptions(OutputKind.WindowsApplication,
            optimizationLevel: OptimizationLevel.Release, platform: Platform.X64,
            allowUnsafe: true, deterministic: true);
        var project = CSharpCompilation.Create("SDRSnip", new[]{tree}, refs, options);
        using var icon = File.OpenRead(Path.Combine(root, "src", "SDRSnip.ico"));
        using var resources = project.CreateDefaultWin32Resources(true, false, null, icon);
        using var bytes = new MemoryStream();
        var result = project.Emit(bytes, win32Resources: resources);
        if (!result.Success) throw new Exception(string.Join("\n",result.Diagnostics));
        return bytes.ToArray();
    }
}
'@
}
$bytes = [SnipBuild]::Compile($PSScriptRoot)
$folder = Join-Path $PSScriptRoot "build"
[void][IO.Directory]::CreateDirectory($folder)
$file = Join-Path $folder "SDRSnip.exe"
[IO.File]::WriteAllBytes($file, $bytes)
[Microsoft.CodeAnalysis.Compilation].Assembly.FullName
Get-FileHash -Algorithm SHA256 -LiteralPath $file
