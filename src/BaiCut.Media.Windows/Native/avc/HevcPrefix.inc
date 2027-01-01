// BaiCut, MIT. A verified partial raster for sparse, single-reference
// screen recordings with wavefront entry points. Never assume that a large
// compressed picture is a random-access point. If no complete refresh can be
// proven, throw away this entire attempt and restart at the real IDR.
static int hls_decode_entry(HEVCContext *,GetBitContext *);
static int slice_substreams_init(HEVCContext *,const H2645NAL *);

BCSeekPrefix *bc_prefix_owner(AVCodecContext *);
typedef struct BCBand {
    BCSeekPrefix *log;
    int possible,bad,provisional;
    int valid[BC_ROWS];
    uint64_t bits[BC_ROWS*4];
} BCBand;
static _Thread_local BCBand *bc_band;
// Refuse a temporal predictor outside the previous raster. Do this before
// mvs.c can read a colocated vector that was never produced. The associated
// partition will then be excluded by bc_motion, regardless of its fallback.
int bc_hevc_temporal_available(int,int,int,int);
int bc_hevc_temporal_available(int x,int y,int w,int h)
{
    if(!bc_band)return 1;
    int row=y>>5;
    if(row<0 || row>=BC_ROWS)return 0;
    int col=((y+h)>>5)==row ? (x+w)>>5 : (x+w/2)>>5;
    return col<bc_band->log->previous[row];
}

static inline uint64_t bc_low_mask(int n) { return (UINT64_C(1)<<n)-1; }

// Coordinates are luma samples. The footprint includes both interpolation
// filters. A negative coordinate extends the true edge of the picture.
static int bc_rectangle(const BCSeekPrefix *c,int x,int y,int u,int v)
{
    if(u>=BC_FRONT*32 || v>=BC_ROWS*32)return 0;
    uint64_t pixels=bc_low_mask((FFMAX(u,0)>>3)+1) & ~bc_low_mask(FFMAX(x,0)>>3);
    int top=FFMAX(y,0)>>3,last=FFMAX(v,0)>>3;
    for (int i=top;i<=last;i++)if((c->safe[i]&pixels)!=pixels)return 0;
    return 1;
}

// Only admit a full picture if every single inter prediction has a known
// antecedent. Otherwise keep a smaller, conservative set of valid 8x8 cells.
static void bc_motion(int x,int y,int w,int h,const MvField *mv)
{
    BCBand *a=bc_band;
    if (mv->pred_flag!=PF_L0 || mv->ref_idx[0] || ((x|y|w|h)&7) || w>32 || h>32 ||
        w<8 || h<8 || x<0 || y<0 || (x&31)+w>32 || (y&31)+h>32) {
        a->bad=1;a->possible=0;return;
    }
    int u=x>>5,v=y>>5;
    if (v>=BC_ROWS || u>=BC_FRONT-v){a->possible=0;return;}
    const BCSeekPrefix *c=a->log;
    int past=c->previous[v];
    if(u>=past || (x+w>=past*32 && ((y+h)>>5)==v) ||
       (v && u+1>=a->valid[v-1]) || u>=a->valid[v]){
        a->valid[v]=FFMIN(a->valid[v],u);
        a->possible=0;
        return;
    }
    int dx=mv->mv[0].x,dy=mv->mv[0].y;
    if (!dx && !dy) {
        uint64_t mask=bc_low_mask(w>>3)<<(x>>3);
        for(int row=y>>3;row<(y+h)>>3;row++) {
            uint64_t lost=mask&~c->safe[row];
            if (lost) {a->possible=0;a->bits[row]&=~lost;}
        }
    } else {
        int pad_x=(dx&7)?6:0,pad_y=(dy&7)?6:0;
        for(int i=y;i<y+h;i+=8)for(int j=x;j<x+w;j+=8) {
            int sx=j+(dx>>2),sy=i+(dy>>2);
            if(!bc_rectangle(c,sx-pad_x,sy-pad_y,sx+7+pad_x,sy+7+pad_y)) {
                a->bits[i>>3]&=~(UINT64_C(1)<<(j>>3));
                a->possible=0;
            }
        }
    }
}

// Intra prediction depends on reconstructed neighbours in raster order.
// Invalidate a whole mixed CTU if even one such neighbour is uncertain.
// Then account for vertical followed by horizontal deblocking, with a
// guard band for delayed CTU edges. Nothing outside these bits can be used.
static void bc_finish_partial(BCBand *a,const HEVCLayerContext *l,const HEVCSPS *q)
{
    BCSeekPrefix *c=a->log;
    uint32_t known[BC_ROWS]={0};
    for(int y=0;y<BC_ROWS;y++) {
        int limit=BC_FRONT-y,valid=a->valid[y];
        c->previous[y]=valid;
        for(int x=0;x<limit;x++) {
            const MvField *mv=l->cur_frame->tab_mvf+y*4*q->min_pu_width+x*4;
            uint64_t m=UINT64_C(15)<<(4*x);
            int intra=0;
            uint64_t bits=m;
            for(int i=0;i<4;i++){
                bits &= a->bits[y*4+i];
                for(int j=0;j<4;j++)intra|=(mv[i*q->min_pu_width+j].pred_flag==PF_INTRA);
            }
            int next= x>=valid;
            if (intra && !next) {
                uint32_t self=1u<<x, left=self>>1,above=left|self|(self<<1);
                if (bits!=m || (known[y]&left)!=left || (y && (known[y-1]&above)!=above))next=1;
            }
            if(next) {
                for(int i=0;i<4;i++)a->bits[y*4+i]&=~m;
            } else if(bits==m)known[y]|=1u<<x;
        }
    }
    uint64_t tmp[BC_ROWS*4];
    for(int j=0;j<4*BC_ROWS;j++){
        uint64_t src=a->bits[j],lost=0;
        for(uint64_t b=(src^(src<<1))&~UINT64_C(1);b;b&=b-1){
            int i=__builtin_ctzll(b);
            const uint8_t *bs=l->vertical_bs+2*(i+j*l->bs_width);
            if(i>=a->valid[j>>2]*4 || bs[0] || bs[l->bs_width])lost|=UINT64_C(3)<<(i-1);
        }
        tmp[j]=src&~lost;
        c->safe[j]=j<(BC_ROWS-2)*4?tmp[j]&bc_low_mask(4*(BC_FRONT-(j>>2)-4)):0;
    }
    for(int j=1;j<=(BC_ROWS-2)*4;j++) {
        for(uint64_t b=tmp[j]^tmp[j-1];b;b&=b-1){
            int i=__builtin_ctzll(b);
            const uint8_t *bs=l->horizontal_bs+2*(i+j*l->bs_width);
            if ((i>>2)>=FFMIN(a->valid[(j-1)>>2],a->valid[j>>2]) || bs[0] || bs[1]){
                c->safe[j]&=~(UINT64_C(1)<<i);
                c->safe[j-1]&=~(UINT64_C(1)<<i);
            }
        }
    }
}

// One picture's scratch metadata. Clear only the covered rows until a
// candidate needs to continue. A zero end means through the padding row.
static void bc_filter_maps(const HEVCLayerContext *l,const HEVCSPS *q,int start,int end)
{
    int by=start>>2, bm=end?end>>2:l->bs_height;
    int ty=start>>q->log2_min_tb_size, tm=end?end>>q->log2_min_tb_size:q->min_tb_height;
    int py=start>>q->log2_min_pu_size, pm=end?end>>q->log2_min_pu_size:q->min_pu_height+1;
    int stride=q->min_pu_width+1;
    memset(l->horizontal_bs+by*l->bs_width,0,l->bs_width*(bm-by));
    memset(l->vertical_bs+by*l->bs_width,0,l->bs_width*(bm-by));
    memset(l->cbf_luma+ty*q->min_tb_width,0,q->min_tb_width*(tm-ty));
    memset(l->is_pcm+py*stride,0,stride*(pm-py));
}

static int bc_decode_band(HEVCContext *s,GetBitContext *gb,const H2645NAL *nal)
{
    BCSeekPrefix *prefix=bc_prefix_owner(s->avctx);
    if(!prefix)return hls_decode_entry(s,gb);
    const HEVCPPS *p=s->pps;
    const HEVCSPS *q=p->sps;
    const HEVCFrame *pic=s->cur_frame;
    int i=s->poc, pictures=0;
    for (int n=0;n<s->pkt.nb_nals;n++)
        pictures+=s->pkt.nals[n].type<=31;
    if(pictures!=1 || !pic || !pic->f || !pic->tab_mvf || (pic->f->flags&AV_FRAME_FLAG_INTERLACED) ||
        !p->entropy_coding_sync_enabled_flag || s->sh.num_entry_point_offsets!=q->ctb_height-1 ||
        i<0 || i>=prefix->count || pic->f->pts!=i || pic->needs_fg || s->cur_layer!=0 || s->temporal_id ||
        (i==0 ? !IS_IDR(s) || s->sh.slice_type!=HEVC_SLICE_I : s->sh.slice_type!=HEVC_SLICE_P ||
        !pic->refPicList || pic->refPicList[0].nb_refs!=1 || !pic->refPicList[0].ref[0] ||
        pic->refPicList[0].isLongTerm[0] || pic->refPicList[0].ref[0]->poc!=i-1 ||
        !pic->refPicList[0].ref[0]->f || pic->refPicList[0].ref[0]->f->pts!=i-1 ||
        (s->sh.slice_temporal_mvp_enabled_flag && s->collocated_ref!=pic->refPicList[0].ref[0])) ||
        !s->sh.first_slice_in_pic_flag || s->slice_idx || s->sh.slice_addr || p->tiles_enabled_flag ||
        p->weighted_pred_flag || p->transquant_bypass_enable_flag || p->transform_skip_enabled_flag ||
        p->constrained_intra_pred_flag || p->cross_component_prediction_enabled_flag ||
        p->log2_parallel_merge_level>5 || s->sh.cu_chroma_qp_offset_enabled_flag ||
        q->sao_enabled || q->pcm_enabled || q->bit_depth!=8 || q->chroma_format_idc!=1 ||
        q->log2_ctb_size!=5 || q->log2_min_cb_size!=4 || q->log2_min_pu_size!=3 ||
        q->width<BC_FRONT*32+128 || q->height<BC_ROWS*32+128 || q->width!=prefix->w || q->height!=prefix->h ||
        pic->f->format!=AV_PIX_FMT_YUV420P || pic->f->crop_top || pic->f->crop_bottom ||
        pic->f->crop_left || pic->f->crop_right || s->avctx->active_thread_type==FF_THREAD_SLICE) {
        atomic_store(&prefix->bad,1);
        return AVERROR_INVALIDDATA;
    }
    // Other frame workers may already be queued when a preceding frame
    // begins a potential refresh. Let them resume row dependencies instead
    // of serializing the first wave of the suffix on INT_MAX.
    if (!atomic_load(&prefix->full) && i>0 && s->avctx->active_thread_type==FF_THREAD_FRAME) {
        ff_progress_frame_await(&pic->refPicList[0].ref[0]->tf,1);
        if(!atomic_load(&prefix->full))
            ff_progress_frame_await(&pic->refPicList[0].ref[0]->tf,BC_ROWS*32-4);
    }
    if(atomic_load(&prefix->full)){
        bc_filter_maps(&s->layers[0],q,0,0);
        return hls_decode_entry(s,gb);
    }
    if (prefix->decoded!=i || atomic_load(&prefix->bad) || slice_substreams_init(s,nal)<0) {
        atomic_store(&prefix->bad,1);
        return AVERROR_INVALIDDATA;
    }
    for(int row=0;row<q->ctb_height;row++){
        if(s->sh.offset[row]<0 || s->sh.size[row]<2 || s->sh.offset[row]>nal->size-s->sh.size[row]) {
            atomic_store(&prefix->bad,1);
            return AVERROR_INVALIDDATA;
        }
    }
    BCBand scan={.log=prefix,.possible=i>0};
    for(int a=0;a<BC_ROWS;a++){
        scan.valid[a]=BC_FRONT-a;
        for(int row=0;row<4;row++)scan.bits[a*4+row]=bc_low_mask((BC_FRONT-a)*4);
    }
    bc_filter_maps(&s->layers[0],q,0,BC_ROWS*32);
    bc_band=&scan;
    int ret=hls_decode_entry(s,gb);
    bc_band=NULL;
    if (ret!=q->ctb_size || scan.bad) {
        atomic_store(&prefix->bad,1);
        return AVERROR_INVALIDDATA;
    }
    if(scan.provisional && !scan.possible) {
        atomic_store(&prefix->bad,1);
        return ret;
    }
    if (scan.possible) {
        atomic_store(&prefix->full,i);
        return ret;
    }
    bc_finish_partial(&scan,&s->layers[0],q);
    prefix->decoded++;
    return ret;
}
