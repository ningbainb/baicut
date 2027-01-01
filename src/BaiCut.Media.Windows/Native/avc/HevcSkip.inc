// BaiCut, MIT. Included before the single-slice raster loop in hevcdec.c.
// The FFmpeg slice parser, DPB, CABAC state, row waits, boundary filters
// and progress reporting remain responsible for the decoded picture.
int bc_hevc_skip_bins(HEVCLocalContext *, int, const uint8_t *, const uint8_t *);
int bc_hevc_origins(AVCodecContext *, AVFrame *, const AVFrame *,
                    uint32_t **, uint32_t **, const uint32_t **);

typedef struct BCHevcRun {
    uint8_t plain[128*128];
    uint32_t *old, *next;
    const uint32_t *source;
    const HEVCFrame *ref;
    int stride;
} BCHevcRun;

static int bc_hevc_open_run(BCHevcRun *r, HEVCContext *s, const HEVCLayerContext *l)
{
    const HEVCPPS *p=s->pps;
    const HEVCSPS *q=p->sps;
    if (s->sh.slice_type!=HEVC_SLICE_P || s->cur_layer!=0 || s->temporal_id ||
        !s->sh.first_slice_in_pic_flag || s->slice_idx || s->sh.slice_addr ||
        p->tiles_enabled_flag || p->weighted_pred_flag || p->transquant_bypass_enable_flag ||
        p->log2_parallel_merge_level>5 || s->sh.cu_chroma_qp_offset_enabled_flag ||
        q->sao_enabled || q->bit_depth!=8 || q->chroma_format_idc!=1 ||
        q->log2_ctb_size!=5 || q->log2_min_cb_size!=4 || q->log2_min_pu_size!=3 ||
        q->width>4096 || q->height>4096 || (q->width&31) || (q->height&15) ||
        q->width<256 || q->height<128 || !l->cur_frame || !l->cur_frame->refPicList ||
        s->avctx->active_thread_type==FF_THREAD_SLICE) return 0;
    int slices=0;
    for(int i=0;i<s->pkt.nb_nals;i++)slices+=s->pkt.nals[i].type<=31;
    if(slices!=1)return 0;
    const RefPicList *list=&l->cur_frame->refPicList[0];
    if (list->nb_refs!=1 || list->isLongTerm[0] || !list->ref[0] ||
        list->ref[0]==l->cur_frame || !list->ref[0]->f ||
        !bc_hevc_origins(s->avctx,l->cur_frame->f,list->ref[0]->f,
                         &r->old,&r->next,&r->source)) return 0;
    r->ref=list->ref[0];
    r->stride=q->ctb_width;
    memset(r->plain,0,q->ctb_size);
    return 1;
}

// Normal decoding can establish the first zero vector in a row, or the
// first after a moving region. A split or residual is never a plain CTU.
static int bc_hevc_plain(const HEVCLayerContext *l, const HEVCSPS *q, int x, int y)
{
    int cb=(y>>4)*q->min_cb_width+(x>>4);
    if (y+32>q->height || l->tab_ct_depth[cb] || !l->skip_flag[cb])return 0;
    const MvField *mv=&l->cur_frame->tab_mvf[(y>>3)*q->min_pu_width+(x>>3)];
    return mv->pred_flag==PF_L0 && !mv->ref_idx[0] && !mv->mv[0].x && !mv->mv[0].y;
}

// The filter is one CTU behind reconstruction. At that point the four
// neighbouring blocks have supplied all external boundary strengths.
// A zero motion skip has no internal edges. Only transfer its identity
// when none of these boundaries can change even a single sample.
static inline int bc_hevc_vertical(const uint8_t *p, int stride)
{
    return p[0] | p[stride] | p[2*stride] | p[3*stride] |
           p[4*stride] | p[5*stride] | p[6*stride] | p[7*stride];
}

static inline void bc_hevc_seal(const BCHevcRun *r, const HEVCLayerContext *l,
                                int x, int y, int pos)
{
    const uint8_t *a=r->plain+pos;
    if (!*a)return;
    int w=r->stride;
    int bw=l->bs_width;
    int index=(x+y*bw)>>2;
    if ((y && !a[-w] && AV_RN64(l->horizontal_bs+index)) ||
        (!a[w] && AV_RN64(l->horizontal_bs+index+8*bw)) ||
        (x && !a[-1] && bc_hevc_vertical(l->vertical_bs+index,bw)) ||
        (x+32<w*32 && !a[1] && bc_hevc_vertical(l->vertical_bs+index+8,bw)))return;
    r->next[pos]=r->source[pos];
}

static inline void bc_hevc_commit(BCHevcRun *r, HEVCLocalContext *lc, const HEVCLayerContext *l,
                                  const HEVCPPS *p, int x, int y, int i)
{
    int w=r->stride;
    if (!x || !y) {
        ff_hevc_hls_filters(lc,l,p,x,y,32);
        return;
    }
    int at=i-w-1;
    bc_hevc_seal(r,l,x-32,y-32,at);
    if(x+32>=p->sps->width)bc_hevc_seal(r,l,x,y-32,i-w);
    // Filtering at (x-32,y-32) also finishes the horizontal edge
    // on the CTU to its left. Preserve row and frame progress signals.
    if(x+32<p->sps->width && y+32<p->sps->height && r->plain[at] &&
       (x==32 || r->plain[at-1]) &&
       (y==32 || (r->plain[at-w] && (x==32 || r->plain[at-w-1]))))return;
    ff_hevc_hls_filters(lc,l,p,x,y,32);
}

static inline void bc_hevc_rows(uint8_t *dst, const uint8_t *src, int pitch, int rows, int bytes)
{
    // Widths are 16-byte multiples. A constant-sized row stays inline
    // instead of an out-of-line memcpy for each short changed strip.
    if (bytes<=64){
        while(rows--) {
            if(bytes==48)memcpy(dst,src,48);
            else if(bytes==64)memcpy(dst,src,64);
            else if(bytes==16)memcpy(dst,src,16);
            else memcpy(dst,src,32);
            src+=pitch;dst+=pitch;
        }
        return;
    }
    for(int i=0;i<rows;i++){
        int col=0;
        while(col+64<=bytes){
            memcpy(dst+col,src+col,64);col+=64;
        }
        for(;col<bytes;col+=16)memcpy(dst+col,src+col,16);
        src+=pitch;dst+=pitch;
    }
}

static void bc_hevc_copy(const BCHevcRun *r, AVFrame *dst, int index, int x, int y, int n)
{
    const AVFrame *src=r->ref->f;
    // Compare provenance, not a hash. Only a pixel block in this same
    // recycled picture allocation can be left in place.
    for (int first=0;first<n;) {
        if (r->old[index+first]==r->source[index+first]) {++first;continue;}
        int after=first+1;
        while (after<n && r->old[index+after]!=r->source[index+after])++after;
        for (int p=0;p<3;p++) {
            int size=p?16:32, pitch=dst->linesize[p];
            size_t offset=(size_t)y*size*pitch+(x+first)*size;
            uint8_t *d=dst->data[p]+offset;
            const uint8_t *a=src->data[p]+offset;
            if(after==first+1) {
                if(p)bc_hevc_rows(d,a,pitch,16,16);
                else bc_hevc_rows(d,a,pitch,32,32);
            } else if(after==first+2) {
                if(p)bc_hevc_rows(d,a,pitch,16,32);
                else bc_hevc_rows(d,a,pitch,32,64);
            } else bc_hevc_rows(d,a,pitch,size,(after-first)*size);
        }
        first=after;
    }
}

static int bc_hevc_run(BCHevcRun *r, HEVCLocalContext *lc, const HEVCLayerContext *l,
                        const HEVCPPS *p, int x, int y, int pos)
{
    const HEVCSPS *q=p->sps;
    const HEVCContext *s=lc->parent;
    const int w=r->stride;
    // Leave CABAC row init, WPP state save (after CTU 2), the final CTU
    // and all partial rows to FFmpeg, including its end-of-slice checks.
    if (x<64 || y+32>=q->height || !r->plain[pos-1])return 0;
    const int up=((y>>4)-1)*q->min_cb_width+(x>>4);
    const int limit=w-(x>>5)-1;
    int n=bc_hevc_skip_bins(lc,limit,y?l->tab_ct_depth+up:NULL,y?l->skip_flag+up:NULL);
    if (!n)return 0;
    const Mv zero={0};
    hevc_await_progress(s,r->ref,&zero,y,32);
    bc_hevc_copy(r,l->cur_frame->f,pos,x>>5,y>>5,n);

    // At a CTU boundary a skipped QP group inherits the previous
    // predictor. No transform, chroma offset, or QP delta is signalled.
    lc->ct_depth=0;
    if (p->cu_qp_delta_enabled_flag) {
        lc->tu.is_cu_qp_delta_coded=0;
        lc->tu.cu_qp_delta=0;
        ff_hevc_set_qPy(lc,l,p,x,y,5);
    }
    lc->qPy_pred=lc->qp_y;
    for (int j=0;j<2;j++) {
        int k=((y>>4)+j)*q->min_cb_width+(x>>4);
        memset(l->skip_flag+k,1,2*n);
        memset(l->tab_ct_depth+k,0,2*n);
        memset(l->qp_y_tab+k,lc->qp_y,2*n);
    }
    const MvField mv[4]={{.pred_flag=PF_L0},{.pred_flag=PF_L0},
                         {.pred_flag=PF_L0},{.pred_flag=PF_L0}};
    for (int j=0;j<4;j++) {
        int k=((y>>3)+j)*q->min_pu_width+(x>>3);
        memset(l->tab_ipm+k,INTRA_DC,4*n);
        for (int i=0;i<n;i++)memcpy(l->cur_frame->tab_mvf+k+4*i,mv,sizeof(mv));
    }
    memset(l->tab_slice_address+pos,0,n*sizeof(*l->tab_slice_address));
    memset(l->filter_slice_edges+pos,s->sh.slice_loop_filter_across_slices_enabled_flag,n);
    memset(r->plain+pos,1,n);
    for (int i=0;i<n;i++) {
        l->deblock[pos+i].beta_offset=s->sh.beta_offset;
        l->deblock[pos+i].tc_offset=s->sh.tc_offset;
        if (y && !r->plain[pos-w+i] && !s->sh.disable_deblocking_filter_flag)
            ff_hevc_deblocking_boundary_strengths(lc,l,p,x+32*i,y,5);
        bc_hevc_commit(r,lc,l,p,x+32*i,y,pos+i);
    }
    return n;
}
