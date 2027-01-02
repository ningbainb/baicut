// Copyright (c) BaiCut contributors. MIT. See third_party for the
// separately replaceable FFmpeg library and its corresponding source.
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <emmintrin.h>
#include <libavcodec/avcodec.h>
#include <libavutil/error.h>
#include <libavutil/frame.h>

#include "PlanePool.h"
#include "SeekPrefix.h"
#ifndef BC_ENABLE_PREFIX
#define BC_ENABLE_PREFIX 1
#endif
#define API __declspec(dllexport)
typedef struct BCReader {
    BCPlanes surfaces; // first member, also used by the optional allocator
    BCSeekPrefix prefix;
    AVCodecContext *codec;
    uint8_t *anchor;
    int armed, step, length;
    int64_t goal;
    atomic_int invalid,parking;
    atomic_llong filled;
    AVPacket *packet;
    AVFrame *frame;
    int width, height;
} BCReader;

#include "Reference.h"

API void bc_avc_close(BCReader *r)
{
    if (!r) return;
    avcodec_free_context(&r->codec);
    av_freep(&r->anchor);
    av_frame_free(&r->frame);
    av_buffer_pool_uninit(&r->surfaces.pool);
    av_packet_free(&r->packet);
    free(r);
}

API int bc_avc_abi(void) { return 5; }

API BCReader *bc_avc_open_codec(int width, int height, int threads, int hevc)
{
    if (width < 32 || width > 4096 || height < 32 || height > 4096 ||
        ((width | height) & 1) || threads < 1 || threads > 12) return NULL;
    if (hevc != 0 && hevc != 1) return NULL;
    const AVCodec *avc = avcodec_find_decoder(hevc ? AV_CODEC_ID_HEVC : AV_CODEC_ID_H264);
    BCReader *r = calloc(1, sizeof(*r));
    if (!avc || !r) { free(r); return NULL; }
    r->width = width;
    r->height = height;
    atomic_init(&r->invalid,0);
    atomic_init(&r->parking,0);
    atomic_init(&r->filled,-1);
    r->codec = avcodec_alloc_context3(avc);
    r->frame = av_frame_alloc();
    r->packet = av_packet_alloc();
    if (r->codec && r->frame && r->packet) {
        r->codec->max_pixels = 4096 * 4096;
        r->codec->thread_type = FF_THREAD_FRAME;
        r->codec->thread_count = threads;
        r->codec->opaque=r;
        if (bc_planes_init(&r->surfaces,width,height,!hevc)) {
            r->codec->get_buffer2=bc_get_picture;
        }
        r->codec->pkt_timebase = (AVRational){1, 10000000};
        r->codec->err_recognition = AV_EF_CAREFUL | AV_EF_EXPLODE;
        r->codec->apply_cropping = 1;
        if (avcodec_open2(r->codec, avc, NULL) >= 0) return r;
    }
    bc_avc_close(r);
    return NULL;
}

// One owner, one timestamp domain. Flush reference state between independent
// GOPs but retain the bounded frame pool and the codec's worker threads.
API int bc_avc_begin(BCReader *r)
{
    if (!r) return 0;
    av_frame_unref(r->frame);
    avcodec_flush_buffers(r->codec);
    r->prefix.count=0;
    r->armed=0; // reuse one buffer for this edit burst
    return 1;
}

// This mode is opt-in and accepts one contiguous IDR-relative packet
// sequence only. Partial pictures are private decoder inputs. No draining,
// anchoring or copying one is permitted. A failure requires a fresh flush.
BCSeekPrefix *bc_prefix_owner(AVCodecContext *ctx)
{
    BCReader *r=ctx->opaque;
    return r && r->prefix.count ? &r->prefix : NULL;
}

API int bc_avc_prefix(BCReader *r,int frames)
{
    if(!r || r->armed)return 0;
    BCSeekPrefix *p=&r->prefix;
    if(!frames){
        int full=p->count && !atomic_load(&p->bad) ? atomic_load(&p->full) : 0;
        return full>0 ? full : 0;
    }
    if(!BC_ENABLE_PREFIX || p->count || frames<64 || frames>512 ||
       (r->width&(r->codec->codec_id==AV_CODEC_ID_HEVC?31:15)) || (r->height&15) || !r->surfaces.pool)return 0;
    p->w=r->width;p->h=r->height;p->count=frames;p->decoded=p->submitted=0;
    atomic_init(&p->bad,0);
    atomic_init(&p->full,0);
    return 1;
}

int bc_avc_parking(const AVCodecContext *ctx)
{
    const BCReader *r=ctx->opaque;
    return r && atomic_load(&r->parking);
}

// Release the expensive pixel allocations on idle. avcodec_flush_buffers
// synchronizes all decoder threads before we detach the picture pool.
// Keep the reusable thread contexts and scratch tables for a later seek.
API int bc_avc_park(BCReader *r)
{
    if (!r) return 0;
    atomic_store(&r->parking,1);
    int ok=bc_avc_begin(r);
    atomic_store(&r->parking,0);
    if (!ok) return 0;
    av_freep(&r->anchor);
    BCPlanes *a = &r->surfaces;
    if (a->pool) {
        av_buffer_pool_uninit(&a->pool);
        a->pool = av_buffer_pool_init(a->size, bc_allocate_picture);
        if (!a->pool) return 0;
    }
    return 1;
}

#include "VideoDevice.h"

// SourceReader owns its buffer. Give the codec a padded, ref-counted copy
// so it can decode asynchronously after the borrowed sample is unlocked.
API int bc_avc_push(BCReader *r, const uint8_t *data, int bytes, int64_t pts, int flags, int64_t duration)
{
    if (!r || !data || bytes < 4 || bytes > 32*1024*1024 || pts < 0) return 0;
    if(r->prefix.count){
        if(pts!=r->prefix.submitted || pts>=r->prefix.count || atomic_load(&r->prefix.bad)){
            atomic_store(&r->prefix.bad,1);
            return 0;
        }
        r->prefix.submitted++;
    }
    AVPacket *p = r->packet;
    if (av_new_packet(p, bytes) < 0) return 0;
    memcpy(p->data, data, bytes);
    p->pts = pts;
    p->duration = duration;
    if (flags & 1) p->flags |= AV_PKT_FLAG_KEY;
    // Only non-target dependencies may be discarded, and only when the
    // bitstream itself marks them as unnecessary for any later picture.
    // Let the AVC decoder parse the reference flags; B != disposable.
    r->codec->skip_frame = (flags & 2) ? AVDISCARD_NONREF : AVDISCARD_DEFAULT;
    int result = avcodec_send_packet(r->codec, p);
    av_packet_unref(p);
    if (result < 0) return 0;
    result = avcodec_receive_frame(r->codec, r->frame);
    if (result == AVERROR(EAGAIN)) return 1;
    return result == 0 && !r->frame->decode_error_flags && !(r->frame->flags & AV_FRAME_FLAG_CORRUPT);
}

// The idle indexer uses a serial copy of the same reader. At most one
// picture is exposed per demuxed access unit. Drain delayed frames at EOF.
API int bc_avc_drain(BCReader *r, int first)
{
    if (!r || r->prefix.count) return -1;
    if (first && avcodec_send_packet(r->codec, NULL)<0) return -1;
    int result=avcodec_receive_frame(r->codec,r->frame);
    if (result==AVERROR_EOF || result==AVERROR(EAGAIN)) return 0;
    return result<0 ? -1 : 1;
}

API int bc_avc_ready(BCReader *r, int64_t *pts, int64_t *duration)
{
    if (!r || r->prefix.count || !pts || !duration) return -1;
    AVFrame *f=r->frame;
    if (!f->data[0]) return 0;
    if (f->pts<0 || f->decode_error_flags || (f->flags&AV_FRAME_FLAG_CORRUPT)) return -1;
    *pts=f->pts;
    *duration=f->duration;
    return 1;
}

// Drain exactly through the requested packet. Never substitute a keyframe,
// an intermediate picture or a frame with a different presentation time.
API int bc_avc_copy(BCReader *r, uint8_t *dst, int capacity, int64_t pts)
{
    if (!r || !dst || capacity < r->width * r->height * 3 / 2 ||
        (r->prefix.count && pts!=r->prefix.count-1)) return 0;
    AVFrame *f = r->frame;
    if (!f->data[0] || f->pts != pts) {
        if (avcodec_send_packet(r->codec, NULL) < 0) return 0;
        do {
            if (avcodec_receive_frame(r->codec, f) < 0) return 0;
            if (f->decode_error_flags || (f->flags & AV_FRAME_FLAG_CORRUPT)) return 0;
        } while (f->pts != pts);
    }
    if (r->prefix.count && (atomic_load(&r->prefix.full)<=0 || atomic_load(&r->prefix.bad)))return 0;
    if (r->armed && (atomic_load(&r->invalid) ||
        (!r->step && (pts<=r->goal || atomic_load(&r->filled)!=r->goal)))) return 0;
    if (f->format != AV_PIX_FMT_YUV420P || f->width != r->width || f->height != r->height ||
        !f->data[0] || !f->data[1] || !f->data[2] || (f->flags & AV_FRAME_FLAG_INTERLACED) ||
        f->linesize[0] < r->width || f->linesize[1] < r->width/2 || f->linesize[2] < r->width/2)
        return 0;
    const int w = r->width, h = r->height;
    if (f->linesize[0] == w) memcpy(dst, f->data[0], (size_t)w*h);
    else for (int row = 0; row < h; ++row)
        memcpy(dst+(size_t)row*w, f->data[0]+(size_t)row*f->linesize[0], w);
    dst += (size_t)w*h;
    for (int row = 0; row < h/2; ++row, dst += w) {
        const uint8_t *u = f->data[1]+(size_t)row*f->linesize[1];
        const uint8_t *v = f->data[2]+(size_t)row*f->linesize[2];
        int x = 0;
        for (; x+16 <= w/2; x+=16) {
            __m128i a = _mm_loadu_si128((const __m128i*)(u+x));
            __m128i b = _mm_loadu_si128((const __m128i*)(v+x));
            _mm_storeu_si128((__m128i*)(dst+2*x), _mm_unpacklo_epi8(a,b));
            _mm_storeu_si128((__m128i*)(dst+2*x+16), _mm_unpackhi_epi8(a,b));
        }
        for (; x < w/2; ++x) { dst[2*x] = u[x]; dst[2*x+1] = v[x]; }
    }
    av_frame_unref(f);
    return 1;
}

#include "ProRes.inc"
