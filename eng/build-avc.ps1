#requires -Version 7.2
# Rebuild the replaceable LGPL component from a pinned upstream release.
# Neither a global installer nor an FFmpeg installation is needed.
[CmdletBinding()]
param([string]$Cache,[switch]$Offline,[switch]$Refresh,[switch]$WithoutSkipRuns,
      [ValidateRange(1,16)][int]$Jobs=6)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=Split-Path -Parent $PSScriptRoot
if(!$Cache){$Cache=Join-Path $root 'artifacts/native/downloads'}
$Cache=(New-Item -ItemType Directory -Path $Cache -Force).FullName
$src=Join-Path $root 'src/BaiCut.Media.Windows/Native/avc'
$output=(New-Item -ItemType Directory -Path (Join-Path $root 'artifacts/native/avc/win-x64') -Force).FullName
$oldPath=$env:PATH
$oldConversion=$env:MSYS2_ARG_CONV_EXCL

function Get-CodecInput([string]$Name,[string]$Uri,[string]$Sha256) {
    $item=Join-Path $Cache $Name
    if(!(Test-Path -LiteralPath $item -PathType Leaf)){
        if($Offline){throw "Place $Name in $Cache to build offline."}
        $part="$item.$([guid]::NewGuid().ToString('N')).part"
        Invoke-WebRequest -Uri $Uri -OutFile $part -MaximumRetryCount 2
        if((Get-FileHash -LiteralPath $part).Hash -ne $Sha256){throw "Unexpected checksum for $Name"}
        Copy-Item -LiteralPath $part -Destination $item
        Remove-Item -LiteralPath $part
    }
    if((Get-FileHash -LiteralPath $item).Hash -ne $Sha256){throw "Unexpected checksum for $Name"}
    return $item
}

$archive=Get-CodecInput 'ffmpeg-9.1.tar.xz' 'https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz' '1A4D394AE63D190A526CD052EB4415C156B5C5E2DF37EFAB41A7DE0B8FDE2433'
$nasm=Get-CodecInput 'nasm.zip' 'https://www.nasm.us/pub/nasm/releasebuilds/2.16.03/win64/nasm-2.16.03-win64.zip' '3EE4782247BCB874378D02F7EAB4E294A84D3D15F3F6EE2DE2F47A46AA7226E6'
$make=Get-CodecInput 'make.zst' 'https://repo.msys2.org/msys/x86_64/make-4.4.1-3-x86_64.pkg.tar.zst' 'AF0BDBA17F06FE037F0194069ADAA31A8FE45F1A11381501896AEA1FAE37BD5D'
$gitRoot=Split-Path -Parent (Split-Path -Parent (Get-Command git.exe).Source)
$bash=Join-Path $gitRoot 'bin/bash.exe'
if(!(Test-Path -LiteralPath $bash)){throw 'Git for Windows with Bash is required.'}
$zig=Get-Command zig.exe -CommandType Application -ErrorAction SilentlyContinue
if($zig){$zigRoot=Split-Path -Parent $zig.Source}
else{
    $zigRoot=Join-Path (Split-Path -Parent $root) '.local-tools/zig-windows-x86_64-0.13.0'
    if(!(Test-Path "$zigRoot/zig.exe")){
        $zigArchive=Get-CodecInput 'zig.zip' 'https://ziglang.org/download/0.13.0/zig-windows-x86_64-0.13.0.zip' 'D859994725EF9402381E557C60BB57497215682E355204D754EE3DF75EE3C158'
        $zigRoot=Join-Path $Cache 'zig-windows-x86_64-0.13.0'
        if(!(Test-Path "$zigRoot/zig.exe")){[IO.Compression.ZipFile]::ExtractToDirectory($zigArchive,$Cache)}
    }
}
$tar=Join-Path $env:SystemRoot 'System32/tar.exe'
$settings='--disable-all --disable-doc --disable-programs --disable-network --disable-autodetect --enable-debug=0 --disable-stripping --disable-pthreads --enable-w32threads --enable-static --disable-shared --disable-hwaccels --enable-avutil --enable-avcodec --enable-decoder=h264,hevc --enable-optimizations --disable-symver --arch=x86_64 --target-os=mingw32 --enable-cross-compile --nm=true --cc="zig cc -target x86_64-windows-gnu" --ar="zig ar" --ranlib="zig ranlib" --host-cc="zig cc -target x86_64-windows-gnu" --extra-cflags="-O3 -fno-strict-aliasing -ffunction-sections -fdata-sections" --extra-ldflags="-O3" --x86asmexe=nasm'
$local=(New-Item -ItemType Directory -Path (Join-Path $root 'artifacts/native/ffmpeg-9.1-video-x64') -Force).FullName
Push-Location $local
try {
    & $tar -xf $nasm
    if($LASTEXITCODE){throw 'NASM extraction failed'}
    & $tar -xf $make usr/bin/make.exe
    if($LASTEXITCODE){throw 'GNU make extraction failed'}
    $env:PATH="$zigRoot;$local/nasm-2.16.03;$local/usr/bin;$gitRoot/usr/bin;$gitRoot/ucrt64/bin;$oldPath"
    $env:MSYS2_ARG_CONV_EXCL='-D'
    if((zig.exe version) -ne '0.13.0'){throw 'This build expects Zig 0.13.0.'}
    $configure=$Refresh -or !(Test-Path 'build/ffbuild/config.mak') -or !(Test-Path 'options.txt') -or
        ([IO.File]::ReadAllText("$local/options.txt") -ne $settings)
    if($configure){
        & $tar -xf $archive
        if($LASTEXITCODE){throw 'FFmpeg extraction failed'}
    }else{
        & $tar -xf $archive 'ffmpeg-9.1/libavcodec/h264_slice.c' 'ffmpeg-9.1/libavcodec/h264dec.c' 'ffmpeg-9.1/libavcodec/hevc/hevcdec.c'
        if($LASTEXITCODE){throw 'FFmpeg source refresh failed'}
    }
    if(!$WithoutSkipRuns){
        # Flush the entire DPB, SEI and reference state as usual. In a
        # fixed-size software stream, reuse the macroblock workspaces just
        # as across consecutive IDRs. FFmpeg's regular slice-header checks
        # still replace the tables on a format or geometry change.
        $flush=Join-Path $local 'ffmpeg-9.1/libavcodec/h264dec.c'
        $decode=[IO.File]::ReadAllText($flush)
$free=@'
    ff_h264_free_tables(h);
    h->context_initialized = 0;
'@
$reuse=@'
    /* BaiCut: only retain the initialized software workspace, no pictures. */
    if (!h->context_initialized || avctx->hwaccel || !h->ps.sps ||
        !h->ps.sps->frame_mbs_only_flag || h->ps.sps->bit_depth_luma != 8 ||
        avctx->pix_fmt != AV_PIX_FMT_YUV420P || !avctx->opaque) {
        ff_h264_free_tables(h);
        h->context_initialized = 0;
    }
'@
        if(!$decode.Contains($free)){throw 'Unexpected H.264 flush layout'}
        $decode=$decode.Replace('#include "threadframe.h"',"#include `"threadframe.h`"`nint bc_substituted_idr(const AVCodecContext *, const AVFrame *);")
        $decode=$decode.Replace('if (!FIELD_PICTURE(h) && h->current_slice && h->enable_er &&','if (!bc_substituted_idr(h->avctx,h->cur_pic.f) && !FIELD_PICTURE(h) && h->current_slice && h->enable_er &&')
        [IO.File]::WriteAllText($flush,$decode.Replace($free,$reuse),[Text.UTF8Encoding]::new($false))
        $file=Join-Path $local 'ffmpeg-9.1/libavcodec/h264_slice.c'
        $s=[IO.File]::ReadAllText($file)
$hook='static int decode_slice(struct AVCodecContext *avctx, void *arg)'
$call=@'
            ret = ff_h264_decode_mb_cavlc(h, sl);

            if (ret >= 0)
                ff_h264_hl_decode_mb(h, sl);
'@
$replace=@'
            ret = ff_h264_decode_mb_cavlc(h, sl);

            if (ret >= 0) {
                ff_h264_hl_decode_mb(h, sl);
                bc_copy_pskip_run(h, sl);
            }
'@
if(!$s.Contains($hook) -or !$s.Contains($call)){throw 'mismatch H264 decoder source'}
$code=[IO.File]::ReadAllText("$src/SkipRun.inc")
# Both video decoders use the library's normal IDR/POC/reference
# management. The additional hooks operate only on an armed reader.
function Set-CodecHook([string]$Text,[string]$Token,[string]$Replacement) {
    if($Text.Split($Token,[StringSplitOptions]::None).Length -ne 2){throw "Unexpected FFmpeg layout: $Token"}
    return $Text.Replace($Token,$Replacement)
}
$code+=[Environment]::NewLine+[IO.File]::ReadAllText("$src/ReferenceAvc.inc")
$entry='    if (ff_decode_skip_all_pixels(avctx)) {'
$s=Set-CodecHook $s $entry @'
    int bc_action=bc_avc_reference(h,0);
    if(bc_action<0){h->nb_slice_ctx_queued=0;return bc_action;}
    if (bc_action || ff_decode_skip_all_pixels(avctx)) {
'@
$s=Set-CodecHook $s "finish:`n    h->nb_slice_ctx_queued = 0;" @'
finish:
    if (ret>=0 && bc_avc_reference(h,1)<0)ret=AVERROR_INVALIDDATA;
    h->nb_slice_ctx_queued = 0;
'@
$hevcFile=Join-Path $local 'ffmpeg-9.1/libavcodec/hevc/hevcdec.c'
$h=[IO.File]::ReadAllText($hevcFile)
$before='static int decode_slice_data(HEVCContext *s, const HEVCLayerContext *l,'
$h=Set-CodecHook $h $before ([IO.File]::ReadAllText("$src/ReferenceHevc.inc")+"`n"+$before)
$h=Set-CodecHook $h '    s->poc               = s->sh.poc;' @'
    s->poc               = s->sh.poc;
    /* Only the two non-displayed predecessors are relocated. The real
     * saved slice and all following slices retain their source POC and RPS. */
    int bc_seed=bc_seed_depth(s->avctx);
    if (bc_seed>=0) {
        if (IS_IDR(s)) s->poc = s->sh.poc = bc_seed-2;
        else if (s->poc_tid0==bc_seed-2) s->poc = s->sh.poc = bc_seed-1;
    }
'@
$h=Set-CodecHook $h '    s->slice_initialized = 1;' @'
    s->slice_initialized = 1;
    int bc_action=bc_hevc_reference(s,l,0);
    if(bc_action)return bc_action<0?bc_action:0;
'@
$h=Set-CodecHook $h '    av_log(s->avctx, AV_LOG_DEBUG, "Decoded frame with POC' @'
    if (bc_hevc_reference(s,l,1)<0)return AVERROR_INVALIDDATA;
    av_log(s->avctx, AV_LOG_DEBUG, "Decoded frame with POC
'@
[IO.File]::WriteAllText($hevcFile,$h,[Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText($file,$s.Replace($hook,$code+[Environment]::NewLine+$hook).Replace($call,$replace),[Text.UTF8Encoding]::new($false))
    }
    if($configure){
        & $bash -c ("mkdir -p build && cd build && bash ../ffmpeg-9.1/configure "+$settings+' > ../configure.log 2>&1')
        if($LASTEXITCODE){Get-Content configure.log -Tail 16;throw 'FFmpeg configure failed.'}
        [IO.File]::WriteAllText("$local/options.txt",$settings)
    }
    if(!(Select-String -LiteralPath 'configure.log' -SimpleMatch 'License: LGPL version 2.1 or later' -Quiet)){
        throw 'Unexpected FFmpeg feature or license configuration'
    }
    # Rebuild patched translation units even when restoring an older archive timestamp.
    (Get-Item 'ffmpeg-9.1/libavcodec/h264_slice.c').LastWriteTimeUtc=[datetime]::UtcNow
    (Get-Item 'ffmpeg-9.1/libavcodec/h264dec.c').LastWriteTimeUtc=[datetime]::UtcNow
    (Get-Item 'ffmpeg-9.1/libavcodec/hevc/hevcdec.c').LastWriteTimeUtc=[datetime]::UtcNow
    & $bash -c ("cd build && make -j$Jobs libavcodec/libavcodec.a libavutil/libavutil.a > ../compile.log 2>&1")
    if($LASTEXITCODE){Get-Content compile.log -Tail 16;throw 'AVC build failed.'}
    $lib=Join-Path $output 'BaiCut.Avc.dll'
    zig.exe cc -target x86_64-windows-gnu -O3 -s -shared -ffunction-sections -fdata-sections -I "$local/build" -I "$local/ffmpeg-9.1" "$src/BaiCutAvc.c" build/libavcodec/libavcodec.a build/libavutil/libavutil.a -lbcrypt -luser32 -ladvapi32 -lole32 -lshell32 -o $lib
    if($LASTEXITCODE){throw 'AVC link failed.'}
    [IO.File]::WriteAllText("$output/recipe.txt",$settings+[Environment]::NewLine+"WithoutSkipRuns=$($WithoutSkipRuns.IsPresent)")
    Copy-Item -LiteralPath $archive -Destination "$output/ffmpeg-9.1.tar.xz" -Force
    Write-Host "Built $lib"
} finally {
    Pop-Location
    $env:PATH=$oldPath
    $env:MSYS2_ARG_CONV_EXCL=$oldConversion
}
