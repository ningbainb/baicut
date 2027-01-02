// Optional direct playback. Reuse the editor's selected D3D11 device and
// ordinary packet reader. Do not map a decoded picture to the CPU.
#include <libavutil/hwcontext.h>
#include <libavutil/hwcontext_d3d11va.h>

static enum AVPixelFormat bc_video_format(AVCodecContext *c, const enum AVPixelFormat *list)
{
    const BCReader *r = c->opaque;
    if (!r || !c->hw_device_ctx || c->width != r->width || c->height != r->height ||
        c->sw_pix_fmt != AV_PIX_FMT_YUV420P || c->has_b_frames ||
        c->refs > 6 || c->coded_width > 4096 || c->coded_height > 4096)
        return AV_PIX_FMT_NONE;
    for (; *list != AV_PIX_FMT_NONE; ++list) {
        if (*list != AV_PIX_FMT_D3D11) continue;
        AVBufferRef *frames = NULL;
        if (avcodec_get_hw_frames_parameters(c, c->hw_device_ctx, *list, &frames) < 0)
            return AV_PIX_FMT_NONE;
        AVHWFramesContext *pool = (AVHWFramesContext *)frames->data;
        // Single-threaded, no reorder and no loaned output slices. The
        // stock 16-reference pool is unnecessary for this restricted path.
        pool->initial_pool_size = 8;
        if (pool->sw_format != AV_PIX_FMT_NV12 || av_hwframe_ctx_init(frames) < 0) {
            av_buffer_unref(&frames);
            return AV_PIX_FMT_NONE;
        }
        av_buffer_unref(&c->hw_frames_ctx);
        c->hw_frames_ctx = frames;
        return *list;
    }
    return AV_PIX_FMT_NONE;
}

API BCReader *bc_gpu_open(ID3D11Device *device, int width, int height, int hevc)
{
    if (!device || width < 32 || width > 4096 || height < 32 || height > 4096 ||
        ((width | height) & 1) || (hevc != 0 && hevc != 1)) return NULL;
    const AVCodec *codec = avcodec_find_decoder(hevc ? AV_CODEC_ID_HEVC : AV_CODEC_ID_H264);
    if (!codec) return NULL;
    BCReader *r = calloc(1, sizeof(*r));
    if (!r) return NULL;
    r->width = width;
    r->height = height;
    atomic_init(&r->invalid,0);
    atomic_init(&r->parking,0);
    atomic_init(&r->filled,-1);
    r->frame = av_frame_alloc();
    r->packet = av_packet_alloc();
    AVCodecContext *c = r->codec = avcodec_alloc_context3(codec);
    if (!r->frame || !r->packet || !c) goto fail;
    c->hw_device_ctx = av_hwdevice_ctx_alloc(AV_HWDEVICE_TYPE_D3D11VA);
    if (!c->hw_device_ctx) goto fail;
    AVHWDeviceContext *ctx = (AVHWDeviceContext *)c->hw_device_ctx->data;
    AVD3D11VADeviceContext *gpu = ctx->hwctx;
    device->lpVtbl->AddRef(device);
    gpu->device = device;
    if (av_hwdevice_ctx_init(c->hw_device_ctx) < 0) goto fail;
    c->max_pixels = 4096 * 4096;
    c->thread_count = 1;
    c->opaque = r;
    c->get_format = bc_video_format;
    c->pkt_timebase = (AVRational){1,10000000};
    c->err_recognition = AV_EF_CAREFUL | AV_EF_EXPLODE;
    if (avcodec_open2(c, codec, NULL) == 0) return r;
fail:
    bc_avc_close(r);
    return NULL;
}

// Synchronous single-owner ABI. The surface remains valid until the
// next decoder call. Copy the indicated subresource before advancing.
API void *bc_gpu_surface(BCReader *r, int64_t pts, unsigned *slice)
{
    if (!r || !slice || !r->codec->hw_device_ctx) return NULL;
    const AVFrame *f = r->frame;
    if (!f || f->format != AV_PIX_FMT_D3D11 || f->width != r->width ||
        f->height != r->height || f->pts != pts || !f->data[0] ||
        (uintptr_t)f->data[1] >= 8 || f->decode_error_flags ||
        (f->flags & (AV_FRAME_FLAG_CORRUPT | AV_FRAME_FLAG_INTERLACED)) ||
        f->crop_left || f->crop_top || f->color_range == AVCOL_RANGE_JPEG ||
        (f->sample_aspect_ratio.num && f->sample_aspect_ratio.num != f->sample_aspect_ratio.den) ||
        (f->colorspace != AVCOL_SPC_UNSPECIFIED && f->colorspace != AVCOL_SPC_BT709) ||
        (f->color_primaries != AVCOL_PRI_UNSPECIFIED && f->color_primaries != AVCOL_PRI_BT709) ||
        (f->color_trc != AVCOL_TRC_UNSPECIFIED && f->color_trc != AVCOL_TRC_BT709))
        return NULL;
    ID3D11Texture2D *texture = (ID3D11Texture2D *)f->data[0];
    *slice = (unsigned)(uintptr_t)f->data[1];
    texture->lpVtbl->AddRef(texture);
    return texture;
}
