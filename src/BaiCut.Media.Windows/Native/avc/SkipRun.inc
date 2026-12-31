/*
 * BaiCut, MIT. This optional source fragment is included in the separately
 * built LGPL library, immediately before FFmpeg's H.264 decode_slice().
 *
 * H.264 8.4.1.1: in a progressive P slice a skipped block with a left
 * neighbour using reference 0 and vector (0,0) also predicts (0,0).
 * Decode and reconstruct the first such block normally, including its
 * reference-row wait. The rest of its CAVLC skip run within this row
 * then has the same reference, no residuals and no motion. Copy three
 * strips and publish the same neighbour state as the per-block decoder.
 * All nontrivial prediction, filtering, field, slice and format cases
 * remain in the unmodified path. Never read beyond a coded picture.
 */
void bc_trim_strip(AVCodecContext *,AVFrame *,const AVFrame *,int *,int,int *);

#include <emmintrin.h>

// Unchanged rows in the recycled prediction tables are commonly zero.
// Leave those cache lines read-only. The complete check is intentional:
// the buffers are independent of the pixel allocator and of each other.
static inline void bc_clear_predictions(void *base, size_t size)
{
    uint8_t *ptr = (uint8_t *)base;
    const __m128i zero = _mm_setzero_si128();
    for (; size >= 128; size -= 128, ptr += 128) {
        __m128i a = _mm_loadu_si128((const __m128i*)ptr);
        __m128i b = _mm_loadu_si128((const __m128i*)(ptr+16));
        for (int i=32; i<128; i+=32) {
            a = _mm_or_si128(a, _mm_loadu_si128((const __m128i*)(ptr+i)));
            b = _mm_or_si128(b, _mm_loadu_si128((const __m128i*)(ptr+i+16)));
        }
        if (_mm_movemask_epi8(_mm_cmpeq_epi8(_mm_or_si128(a,b), zero)) != 65535)
            memset(ptr, 0, 128);
    }
    if (size) memset(ptr, 0, size);
}

static inline void bc_copy_pskip_run(const H264Context *h, H264SliceContext *sl)
{
    if (sl->mb_skip_run <= 0 || sl->slice_type != AV_PICTURE_TYPE_P ||
        sl->deblocking_filter || h->ps.pps->slice_group_count != 1 || FIELD_OR_MBAFF_PICTURE(h) || sl->list_count != 1 ||
        sl->pwt.use_weight || sl->pwt.use_weight_chroma || h->pixel_shift ||
        !sl->prev_mb_skipped || !IS_SKIP(h->cur_pic.mb_type[sl->mb_xy]) ||
        sl->ref_cache[0][scan8[0]] != 0 ||
        sl->mv_cache[0][scan8[0]][0] || sl->mv_cache[0][scan8[0]][1] ||
        h->avctx->flags & AV_CODEC_FLAG_GRAY)
        return;

    const int x = sl->mb_x + 1, y = sl->mb_y;
    const int count = FFMIN(sl->mb_skip_run, h->mb_width - x);
    if (count <= 0 || x + count + y*h->mb_width > sl->next_slice_idx)
        return;

    const H264Ref *ref = &sl->ref_list[0][0];
    AVFrame *dst = h->cur_pic.f;
    if (!ref->parent || ref->parent->field_picture || !ref->parent->f ||
        ref->parent == h->cur_pic_ptr || ref->reference != PICT_FRAME ||
        !dst || dst->format != AV_PIX_FMT_YUV420P ||
        ref->parent->f->format != dst->format ||
        FFMIN(dst->width, ref->parent->f->width) < 16*(x+count) ||
        FFMIN(dst->height, ref->parent->f->height) < 16*(y+1))
        return;

    for (int plane = 0; plane < 3; ++plane) {
        int span = plane ? 8 : 16;
        if (!ref->data[plane] || !dst->data[plane] ||
            ref->data[plane] == dst->data[plane] ||
            ref->linesize[plane] < span*(x+count) ||
            dst->linesize[plane] < span*(x+count))
            return;
    }

    int start = x, width = count;
    bc_trim_strip(h->avctx, dst, ref->parent->f, &start, y, &width);
    for (int plane = 0; width && plane < 3; ++plane) {
        int span = plane ? 8 : 16;
        for (int line = span*y; line < span*(y+1); ++line)
            memcpy(dst->data[plane] + (size_t)line*dst->linesize[plane] + span*start,
                   ref->data[plane] + (size_t)line*ref->linesize[plane] + span*start,
                   span*width);
    }

    const int first = sl->mb_xy + 1;
    const uint32_t type = h->cur_pic.mb_type[sl->mb_xy];
    bc_clear_predictions(h->non_zero_count[first], count*sizeof(*h->non_zero_count));
    memset(&h->cur_pic.qscale_table[first], sl->qscale, count);
    memset(h->cur_pic.ref_index[0] + 4*first, 0, 4*count);
    for (int row = 4*y; row < 4*(y+1); ++row)
        bc_clear_predictions(&h->cur_pic.motion_val[0][row*h->b_stride+4*x],
               4*count*sizeof(*h->cur_pic.motion_val[0]));
    for (int block = first; block < first+count; ++block) {
        h->cur_pic.mb_type[block] = type;
        h->slice_table[block] = sl->slice_num;
    }
    sl->mb_skip_run -= count;
    sl->mb_x += count;
    sl->mb_xy += count;
}
