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
# FFmpeg 9.1 gates the D3D11 pixel format and shared decoder objects
# behind d3d11va. The reader selects the AV_PIX_FMT_D3D11 path only.
$settings='--disable-all --disable-doc --disable-programs --disable-network --disable-autodetect --enable-debug=0 --disable-stripping --disable-pthreads --enable-w32threads --enable-static --disable-shared --disable-hwaccels --enable-d3d11va --enable-hwaccel=h264_d3d11va,h264_d3d11va2,hevc_d3d11va,hevc_d3d11va2 --enable-avutil --enable-avcodec --enable-decoder=h264,hevc,prores --enable-encoder=prores_aw --enable-avformat --enable-protocol=file --enable-muxer=mov --enable-demuxer=mov --enable-optimizations --disable-symver --arch=x86_64 --target-os=mingw32 --enable-cross-compile --nm=true --cc="zig cc -target x86_64-windows-gnu" --ar="zig ar" --ranlib="zig ranlib" --host-cc="zig cc -target x86_64-windows-gnu" --extra-cflags="-O3 -fno-strict-aliasing -ffunction-sections -fdata-sections" --extra-ldflags="-O3" --x86asmexe=nasm'
$local=(New-Item -ItemType Directory -Path (Join-Path $root 'artifacts/native/ffmpeg-9.1-studio-x64') -Force).FullName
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
        & $tar -xf $archive 'ffmpeg-9.1/libavcodec/h264_slice.c' 'ffmpeg-9.1/libavcodec/h264dec.c' 'ffmpeg-9.1/libavcodec/hevc/hevcdec.c' 'ffmpeg-9.1/libavcodec/hevc/cabac.c' 'ffmpeg-9.1/libavcodec/hevc/mvs.c'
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
    } else {
        extern int bc_avc_parking(const AVCodecContext *);
        if (bc_avc_parking(avctx)) {
            /* alloc_picture() lazily recreates this set as a unit. */
            av_refstruct_pool_uninit(&h->qscale_table_pool);
            av_refstruct_pool_uninit(&h->mb_type_pool);
            av_refstruct_pool_uninit(&h->motion_val_pool);
            av_refstruct_pool_uninit(&h->ref_index_pool);
        }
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
# A frame worker never shares a live vector array with another picture.
# Reuse only returned entries in FFmpeg's synchronized, ref-counted pools.
# Share after the normal dimension reinitialization, like vp9.c.
$avcSetup='    h->width_from_caller    = h1->width_from_caller;'
$s=Set-CodecHook $s $avcSetup @'
    if (h->context_initialized && h1->context_initialized &&
        h->mb_width==h1->mb_width && h->mb_height==h1->mb_height &&
        h->mb_stride==h1->mb_stride && h->b_stride==h1->b_stride &&
        h1->qscale_table_pool && h1->mb_type_pool && h1->motion_val_pool && h1->ref_index_pool) {
        av_refstruct_replace(&h->qscale_table_pool,h1->qscale_table_pool);
        av_refstruct_replace(&h->mb_type_pool,h1->mb_type_pool);
        av_refstruct_replace(&h->motion_val_pool,h1->motion_val_pool);
        av_refstruct_replace(&h->ref_index_pool,h1->ref_index_pool);
    }

    h->width_from_caller    = h1->width_from_caller;
'@
$header=[IO.File]::ReadAllText("$src/SeekPrefix.h")+"`n"
$code+="`n"+$header+[IO.File]::ReadAllText("$src/AvcPrefix.inc")+"`n"
$admission=@'
    sl->mb_skip_run = -1;

    av_assert0(h->block_offset
'@
$s=Set-CodecHook $s $admission @'
    BCSeekPrefix *bc_avc=bc_prefix_owner(avctx);
    if(bc_avc && !bc_avc_admit(h,sl,bc_avc)){
        atomic_store(&bc_avc->bad,1);return AVERROR_INVALIDDATA;
    }
    sl->mb_skip_run = -1;

    av_assert0(h->block_offset
'@
$endRow=@'
                if (sl->mb_y >= h->mb_height) {
                    ff_tlog(h->avctx, "slice end %d %d\n",
'@
$s=Set-CodecHook $s $endRow @'
                if(bc_avc && sl->mb_y>=BC_AVC_ROWS) {
                    int done=bc_avc_band(h,sl,bc_avc);
                    if(done<0){atomic_store(&bc_avc->bad,1);return AVERROR_INVALIDDATA;}
                    if(done)goto finish;
                    if(atomic_load(&bc_avc->full))bc_avc=NULL;
                }
                if (sl->mb_y >= h->mb_height) {
                    ff_tlog(h->avctx, "slice end %d %d\n",
'@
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
$hevcSetup=@'
        if (l->sps != l0->sps) {
            ret = set_sps(s, l, l0->sps);
            if (ret < 0)
                return ret;
        }
'@
$share=@'
        if (l->sps && l->sps==l0->sps && l0->tab_mvf_pool && l0->rpl_tab_pool) {
            av_refstruct_replace(&l->tab_mvf_pool,l0->tab_mvf_pool);
            av_refstruct_replace(&l->rpl_tab_pool,l0->rpl_tab_pool);
        }
'@
$h=Set-CodecHook $h $hevcSetup ($hevcSetup+"`n"+$share)
# The per-CTU table is an array of pointers into the slice-level rpl
# allocation. Keep the pinned FFmpeg type in the sizeof expression.
$h=Set-CodecHook $h 'ctb_count   * sizeof(RefPicListTab)' 'ctb_count * sizeof(*((HEVCFrame *)0)->rpl_tab)'
$bins=Join-Path $local 'ffmpeg-9.1/libavcodec/hevc/cabac.c'
[IO.File]::AppendAllText($bins,"`n"+[IO.File]::ReadAllText("$src/HevcBins.inc"),[Text.UTF8Encoding]::new($false))
# Only a registered, isolated seek may enter the partial raster.
$motion=Join-Path $local 'ffmpeg-9.1/libavcodec/hevc/mvs.c'
$mv=Set-CodecHook ([IO.File]::ReadAllText($motion)) '    const HEVCFrame *ref = s->collocated_ref;' @'
    extern int bc_hevc_temporal_available(int,int,int,int);
    const HEVCFrame *ref=bc_hevc_temporal_available(x0,y0,nPbW,nPbH) ? s->collocated_ref : NULL;
'@
[IO.File]::WriteAllText($motion,$mv,[Text.UTF8Encoding]::new($false))
$prefix=$header+[IO.File]::ReadAllText("$src/HevcPrefix.inc")
$unit='static void hls_prediction_unit(HEVCLocalContext *lc,'
$h=Set-CodecHook $h $unit ($prefix+"`n"+$unit)
$h=Set-CodecHook $h '    if (current_mv.pred_flag & PF_L0) {' @'
    if (bc_band) bc_motion(x0,y0,nPbW,nPbH,&current_mv);
    if (current_mv.pred_flag & PF_L0) {
'@
$h=Set-CodecHook $h '    return hls_decode_entry(s, gb);' '    return bc_decode_band(s,gb,nal);'
$clear=@'
    memset(l->horizontal_bs, 0, l->bs_width * l->bs_height);
    memset(l->vertical_bs,   0, l->bs_width * l->bs_height);
    memset(l->cbf_luma,      0, sps->min_tb_width * sps->min_tb_height);
    memset(l->is_pcm,        0, (sps->min_pu_width + 1) * (sps->min_pu_height + 1));
'@
$h=Set-CodecHook $h $clear '    if(!bc_prefix_owner(s->avctx))bc_filter_maps(l,sps,0,0);'
$raster='static int hls_decode_entry(HEVCContext *s, GetBitContext *gb)'
$h=Set-CodecHook $h $raster ([IO.File]::ReadAllText("$src/HevcSkip.inc")+"`n"+$raster)
$loop='    while (more_data && ctb_addr_ts < sps->ctb_size) {'
$h=Set-CodecHook $h $loop ("    BCHevcRun bc;`n    int bc_scan=!bc_band && bc_hevc_open_run(&bc,s,l);`n"+$loop)
$first=@'
        hls_decode_neighbour(lc, l, pps, sps, x_ctb, y_ctb, ctb_addr_ts);

        ret = ff_hevc_cabac_init(lc, pps, ctb_addr_ts, slice_data, slice_size, 0);
'@
$fast=@'
        if (bc_scan) {
            int n=bc_hevc_run(&bc,lc,l,pps,x_ctb,y_ctb,ctb_addr_ts);
            if (n) { ctb_addr_ts+=n; continue; }
        }
        if (bc_band && !bc_band->possible && !bc_band->provisional) {
            int row=y_ctb>>5;
            if(row>=BC_ROWS)return sps->ctb_size;
            if((x_ctb>>5)>=BC_FRONT-row){
                if(row==BC_ROWS-1)return sps->ctb_size;
                ctb_addr_ts=(row+1)*sps->ctb_width;
                continue;
            }
        }
        hls_decode_neighbour(lc, l, pps, sps, x_ctb, y_ctb, ctb_addr_ts);

        if (bc_band && !x_ctb) {
            const int row=y_ctb>>5;
            if(row==BC_ROWS) {
                // Start downstream workers at the normal row barrier, but
                // keep all output private until every remaining PU is checked.
                bc_filter_maps(l,sps,BC_ROWS*32,0);
                bc_band->provisional=1;
                atomic_store(&bc_band->log->full,-s->poc);
            }
            const uint8_t *data=s->data+s->sh.offset[row];
            int size=s->sh.size[row];
            if(row && ff_init_cabac_decoder(&lc->cc,data,size)<0)return AVERROR_INVALIDDATA;
            ret=ff_hevc_cabac_init(lc,pps,ctb_addr_ts,data,size,1);
        } else ret=ff_hevc_cabac_init(lc,pps,ctb_addr_ts,slice_data,slice_size,0);
'@
$h=Set-CodecHook $h $first $fast
$filter=@'
        ff_hevc_hls_filters(lc, l, pps, x_ctb, y_ctb, ctb_size);
    }

    if (x_ctb + ctb_size >= sps->width &&
'@
$h=Set-CodecHook $h $filter @'
        if (bc_scan) {
            bc.plain[ctb_addr_rs]=bc_hevc_plain(l,sps,x_ctb,y_ctb);
            bc_hevc_commit(&bc,lc,l,pps,x_ctb,y_ctb,ctb_addr_rs);
        } else ff_hevc_hls_filters(lc, l, pps, x_ctb, y_ctb, ctb_size);
    }

    if (x_ctb + ctb_size >= sps->width &&
'@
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
    (Get-Item 'ffmpeg-9.1/libavcodec/hevc/mvs.c').LastWriteTimeUtc=[datetime]::UtcNow
    (Get-Item 'ffmpeg-9.1/libavcodec/hevc/cabac.c').LastWriteTimeUtc=[datetime]::UtcNow
    & $bash -c ("cd build && make -j$Jobs libavformat/libavformat.a libavcodec/libavcodec.a libavutil/libavutil.a > ../compile.log 2>&1")
    if($LASTEXITCODE){Get-Content compile.log -Tail 16;throw 'AVC build failed.'}
    $lib=Join-Path $output 'BaiCut.Avc.dll'
    $prefixEnabled=[int](!$WithoutSkipRuns)
    zig.exe cc -target x86_64-windows-gnu "-DBC_ENABLE_PREFIX=$prefixEnabled" -O3 -s -shared -ffunction-sections -fdata-sections -I "$local/build" -I "$local/ffmpeg-9.1" "$src/BaiCutAvc.c" "$src/ProResTransform.c" build/libavformat/libavformat.a build/libavcodec/libavcodec.a build/libavutil/libavutil.a -lbcrypt -luser32 -ladvapi32 -lole32 -lshell32 -ld3d11 -ldxgi -ldxguid -lmfplat -luuid -o $lib
    if($LASTEXITCODE){throw 'AVC link failed.'}
    [IO.File]::WriteAllText("$output/recipe.txt",$settings+[Environment]::NewLine+"WithoutSkipRuns=$($WithoutSkipRuns.IsPresent)")
    Copy-Item -LiteralPath $archive -Destination "$output/ffmpeg-9.1.tar.xz" -Force
    Write-Host "Built $lib"
} finally {
    Pop-Location
    $env:PATH=$oldPath
    $env:MSYS2_ARG_CONV_EXCL=$oldConversion
}
