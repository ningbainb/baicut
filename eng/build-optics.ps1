#requires -Version 7.2
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
# Use the Windows SDK compiler shipped in System32. Only compile our local HLSL
# during the build; the app never compiles user input or ships shader tools.
Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.IO;
using System.Runtime.InteropServices;

public static class BaiCutShaderBuild {
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr ReadBlob(IntPtr self);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("d3dcompiler_47.dll", CharSet=CharSet.Ansi, ExactSpelling=true)]
    private static extern int D3DCompile(byte[] data, UIntPtr size, string name, IntPtr defs, IntPtr include,
        string main, string profile, uint flags, uint flags2, out IntPtr blob, out IntPtr message);
    private static byte[] Bytes(IntPtr blob) {
        IntPtr vtable=Marshal.ReadIntPtr(blob);
        IntPtr begin=Marshal.GetDelegateForFunctionPointer<ReadBlob>(Marshal.ReadIntPtr(vtable, 3*IntPtr.Size))(blob);
        int count=checked((int)Marshal.GetDelegateForFunctionPointer<ReadBlob>(Marshal.ReadIntPtr(vtable, 4*IntPtr.Size))(blob));
        var bytes=new byte[count];
        Marshal.Copy(begin,bytes,0,count);
        return bytes;
    }
    public static void Build(string path, string main, string profile, string dest) {
        var src=File.ReadAllBytes(path);
        IntPtr blob, message;
        int hr=D3DCompile(src,(UIntPtr)src.Length,"ScreenOptics.hlsl",IntPtr.Zero,IntPtr.Zero,main,profile,
            (1u<<11)|(1u<<15),0,out blob,out message);
        try {
            if(hr<0)throw new InvalidOperationException(message==IntPtr.Zero?hr.ToString("X8"):Encoding.UTF8.GetString(Bytes(message)));
            File.WriteAllBytes(dest,Bytes(blob));
        } finally {
            if(blob!=IntPtr.Zero)Marshal.Release(blob);
            if(message!=IntPtr.Zero)Marshal.Release(message);
        }
    }
}
"@
[IO.Directory]::CreateDirectory($Output) | Out-Null
[BaiCutShaderBuild]::Build($Source,'ScreenVertex','vs_4_0',(Join-Path $Output 'screen.vs.cso'))
[BaiCutShaderBuild]::Build($Source,'ScreenColor','ps_4_0',(Join-Path $Output 'screen.ps.cso'))
$overlay=Join-Path (Split-Path -Parent $Source) 'Overlay.hlsl'
[BaiCutShaderBuild]::Build($overlay,'OverlayColor','ps_4_0',(Join-Path $Output 'overlay.ps.cso'))
