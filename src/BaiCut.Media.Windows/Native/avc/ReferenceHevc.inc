// Only closed, progressive, single-layer I/P streams. Replay the original
// headers to rebuild RPS/POC. Older pictures whose slices are bypassed can
// never be selected by a decoded picture following the saved reference.
int bc_seed_depth(const AVCodecContext *);
int bc_reference_mode(const AVCodecContext *);
int bc_reference(AVCodecContext *, AVFrame *, int, int64_t, int, int, uint8_t **);
int bc_motion_done(AVCodecContext *,int64_t,int);

static int bc_hevc_reference(HEVCContext *s, const HEVCLayerContext *l, int capture)
{
    int mode=bc_reference_mode(s->avctx);
    if(!mode || (mode==1)!=capture)return 0;
    HEVCFrame *cur=l->cur_frame;
    const HEVCSPS *sps=l->sps;
    int idr=s->nal_unit_type==HEVC_NAL_IDR_W_RADL || s->nal_unit_type==HEVC_NAL_IDR_N_LP;
    const RefPicList *list=cur?cur->refPicList:NULL;
    int valid=cur && cur->f && cur->poc==cur->f->pts && cur->tab_mvf && sps && sps->bit_depth==8 && sps->chroma_format_idc==1 &&
        s->cur_layer==0 && !s->temporal_id && !cur->needs_fg &&
        s->sh.first_slice_in_pic_flag && !s->slice_idx &&
        (idr || (s->sh.slice_type==HEVC_SLICE_P && list && list->nb_refs==1 &&
                 !list->isLongTerm[0] && list->ref[0] && list->ref[0]->f && list->ref[0]->poc+1==cur->poc));
    int64_t ref=valid && !idr ? list->ref[0]->f->pts : -1;
    int64_t count=valid?(int64_t)sps->min_pu_width*sps->min_pu_height:0;
    if(count<=0 || count>4096*4096/16){valid=0;count=0;}
    uint8_t *dst=NULL;
    int action=bc_reference(s->avctx,cur?cur->f:NULL,valid,ref,capture,(int)count*5,&dst);
    if(action!=2)return action;
    // Store only the actual L0 vectors and the inter/intra flag. Padding,
    // internal reference indexes and reference-list pointers never escape.
    MvField *field=cur->tab_mvf;
    for(int i=0;i<count;i++) {
        if(capture) {
            int inter=field[i].pred_flag;
            if((inter!=PF_INTRA && inter!=PF_L0) || (inter && field[i].ref_idx[0]))
                return bc_motion_done(s->avctx,0,0);
            dst[i]=inter;
            if(inter)memcpy(dst+count+4*i,&field[i].mv[0],4);
            else memset(dst+count+4*i,0,4);
        } else {
            if(dst[i]>1)return bc_motion_done(s->avctx,0,0);
            field[i]=(MvField){0};
            field[i].pred_flag=dst[i];
            memcpy(&field[i].mv[0],dst+count+4*i,4);
        }
    }
    int result=bc_motion_done(s->avctx,cur->f->pts,1);
    return result<0?result:action;
}
