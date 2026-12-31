// A constrained one-reference progressive stream can resume at a frame
// number wrap. The seed is injected in place of the original IDR, then
// normal P decoding resumes with exactly the original frame numbers.
int bc_reference_mode(const AVCodecContext *);
int bc_reference(AVCodecContext *, AVFrame *, int, int64_t, int, int, uint8_t **);

static int bc_avc_reference(H264Context *h, int capture)
{
    int mode=bc_reference_mode(h->avctx);
    if (!mode || (mode==1)!=capture) return 0;
    const SPS *sps=h->ps.sps;
    const H264SliceContext *sl=h->slice_ctx;
    AVFrame *f=h->cur_pic.f;
    int idr=h->nal_unit_type==H264_NAL_IDR_SLICE;
    int valid=sps && sps->frame_mbs_only_flag && sps->bit_depth_luma==8 &&
        sps->ref_frame_count==1 && sps->poc_type==2 && sps->log2_max_frame_num<=5 &&
        sps->chroma_format_idc==1 && !h->droppable && h->current_slice==1 &&
        sl->first_mb_addr==0 && !FIELD_OR_MBAFF_PICTURE(h) &&
        (!idr || capture || (f && !(f->pts&((1<<sps->log2_max_frame_num)-1)))) &&
        (idr || (sl->slice_type==AV_PICTURE_TYPE_P && sl->ref_count[0]==1));
    const H264Picture *prev=idr?NULL:sl->ref_list[0][0].parent;
    int64_t ref=prev && prev->f ? prev->f->pts : -1;
    if (valid && capture)
        valid=f && sl->frame_num==(f->pts&((1<<sps->log2_max_frame_num)-1));
    return bc_reference(h->avctx,f,valid,ref,capture,0,NULL);
}
