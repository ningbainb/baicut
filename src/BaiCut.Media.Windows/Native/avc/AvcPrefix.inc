// BaiCut, MIT. A private, forward-only prefix for progressive CAVLC.
// Until a complete refresh, retain four rows. A conservative bit denotes
// an entire known 16x16 macroblock (including its two chroma planes).
// No temporal motion prediction, deblocking, reordering or multi-reference.
#define BC_AVC_ROWS 4
BCSeekPrefix *bc_prefix_owner(AVCodecContext *);

static int bc_avc_admit(const H264Context *h,const H264SliceContext *sl,BCSeekPrefix *p)
{
    const SPS *s=h->ps.sps;
    const AVFrame *f=h->cur_pic.f;
    int slices=0;
    for(int k=0;k<h->pkt.nb_nals;k++){
        int t=h->pkt.nals[k].type;
        slices+=(t>=1 && t<=5) || t==19 || t==20 || t==21;
    }
    if(!s || !f || f->pts<0 || f->pts>=p->count || f->format!=AV_PIX_FMT_YUV420P ||
       h->mb_width*16!=p->w || h->mb_height*16!=p->h || h->mb_height<=BC_AVC_ROWS ||
       h->mb_width<8 || f->width!=p->w || f->height!=p->h ||
       f->crop_left || f->crop_right || f->crop_bottom || f->crop_top ||
       (f->flags&AV_FRAME_FLAG_INTERLACED) || h->avctx->active_thread_type==FF_THREAD_SLICE ||
       h->ps.pps->cabac || h->ps.pps->slice_group_count!=1 || h->postpone_filter ||
       sl->deblocking_filter || sl->pwt.use_weight || sl->pwt.use_weight_chroma ||
       slices!=1 || !s->frame_mbs_only_flag || s->bit_depth_luma!=8 ||
       s->ref_frame_count!=1 || s->poc_type!=2 || s->log2_max_frame_num>5 ||
       s->chroma_format_idc!=1 || h->droppable || h->current_slice!=1 ||
       sl->first_mb_addr || FIELD_OR_MBAFF_PICTURE(h) ||
       sl->frame_num!=(f->pts&((1<<s->log2_max_frame_num)-1)))return 0;
    if(!f->pts)return h->nal_unit_type==H264_NAL_IDR_SLICE && sl->slice_type==AV_PICTURE_TYPE_I;
    const H264Ref *r=&sl->ref_list[0][0];
    return h->nal_unit_type==H264_NAL_SLICE && sl->slice_type==AV_PICTURE_TYPE_P &&
        sl->ref_count[0]==1 && sl->list_count==1 && r->reference==PICT_FRAME &&
        r->parent && r->parent!=h->cur_pic_ptr && r->parent->f && !r->parent->field_picture &&
        r->parent->f->pts==f->pts-1 && !r->parent->long_ref;
}

// Each motion field describes a 4x4 sample area. Include the 6-tap
// interpolation and chroma neighbours before checking previous coverage.
static int bc_avc_inter(const H264Context *h,const BCSeekPrefix *p,int x,int y)
{
    const H264Picture *pic=&h->cur_pic;
    int k=x+y*h->mb_stride;
    if(!IS_INTER(pic->mb_type[k]) || AV_RN32(pic->ref_index[0]+4*k))return 0;
    if(IS_SKIP(pic->mb_type[k])) {
        const int16_t *v=pic->motion_val[0][4*x+4*y*h->b_stride];
        if(!v[0] && !v[1])return x<64 && y<BC_AVC_ROWS && ((p->safe[y]>>x)&1);
    }
    for(int b=0;b<4;b++)for(int a=0;a<4;a++) {
        const int16_t *v=pic->motion_val[0][4*x+a+(4*y+b)*h->b_stride];
        int u=16*x+4*a+(v[0]>>2),t=16*y+4*b+(v[1]>>2);
        int dx=(v[0]&7)?4:0,dy=(v[1]&7)?4:0;
        int x0=av_clip(u-dx,0,p->w-1)>>4,x1=av_clip(u+3+dx,0,p->w-1)>>4;
        int y0=av_clip(t-dy,0,p->h-1)>>4,y1=av_clip(t+3+dy,0,p->h-1)>>4;
        if(x1>=64 || y1>=BC_AVC_ROWS)return 0;
        uint64_t mask=(UINT64_MAX<<x0)&(UINT64_MAX>>(63-x1));
        for(int j=y0;j<=y1;j++)if((p->safe[j]&mask)!=mask)return 0;
    }
    return 1;
}

static int bc_avc_band(const H264Context *h,H264SliceContext *sl,BCSeekPrefix *p)
{
    // The real row waits still protect all motion compensation. Only
    // validity propagation needs the previous worker to have finished.
    int n=(int)h->cur_pic.f->pts;
    if(atomic_load(&p->full))return 0;
    if(n && h->avctx->active_thread_type==FF_THREAD_FRAME)
        ff_thread_await_progress(&sl->ref_list[0][0].parent->tf,INT_MAX,0);
    if(atomic_load(&p->full))return 0;
    if(p->decoded!=n || atomic_load(&p->bad))return -1;
    int end=sl->mb_y, possible=n>0;
    if(end==BC_AVC_ROWS){
        // An unresolved intra neighbour poisons the complete block.
        // Beyond 64 columns no inter antecedent is considered known,
        // even if the previous hardware page happens to look identical.
        int intra=0;
        uint64_t next[BC_AVC_ROWS]={0};
        for(int y=0;y<BC_AVC_ROWS;y++){
            for(int x=0;x<h->mb_width;x++){
                uint32_t t=h->cur_pic.mb_type[y*h->mb_stride+x];
                int ok=1;
                if(IS_INTRA(t)){
                    intra++;
                    if(x>=64)continue;
                    uint64_t self=UINT64_C(1)<<x,left=self>>1,above=left|self;
                    if(x+1<h->mb_width)above|=self<<1;
                    ok=possible || ((next[y]&left)==left && (!y || ((next[y-1]&above)==above &&
                       (x!=63 || x+1==h->mb_width))));
                }else if(!n)return -1;
                else ok=bc_avc_inter(h,p,x,y);
                if(!ok)possible=0;
                else if(x<64)next[y]|=UINT64_C(1)<<x;
            }
        }
        if(possible && intra>=h->mb_width){
            // Keep both maps until every remaining macroblock in this
            // picture has been checked against its actual predecessor.
            memcpy(p->safe+BC_AVC_ROWS,next,sizeof(next));
            return 0;
        }
        memcpy(p->safe,next,sizeof(next));
    }else{
        int y=end-1;
        for(int x=0;x<h->mb_width;x++){
            int t=h->cur_pic.mb_type[y*h->mb_stride+x];
            if(!IS_INTRA(t) && !bc_avc_inter(h,p,x,y)){possible=0;break;}
        }
        if(possible){
            if(end==h->mb_height)atomic_store(&p->full,n);
            return 0;
        }
        memcpy(p->safe,p->safe+BC_AVC_ROWS,BC_AVC_ROWS*sizeof(*p->safe));
    }
    // Intentional end of a non-display dependency. Do not ask error
    // concealment to repair the omitted region. Report progress through
    // the regular end-of-picture path. No omitted block is marked safe.
    p->decoded++;
    sl->mb_y=h->mb_height;
    er_add_slice(sl,0,0,-1,h->mb_height,ER_MB_END);
    return 1;
}
