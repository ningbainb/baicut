// Optional lossless seek references. A reader owns one scratch allocation.
// The controlling thread arms it only after a synchronous decoder flush.
// No AVFrame, pointer, private FFmpeg struct or padding goes to disk.
API uint8_t *bc_avc_anchor(BCReader *r, int step, int64_t at, int bytes)
{
    if (!r || r->prefix.count || r->armed || r->codec->thread_count > 8 ||
        (r->width | r->height) & 15) return NULL;
    int capacity=r->width*r->height*2;
    if (step) {
        if (step < 8 || step > 64 || at != -1 || bytes != 0 || r->codec->thread_count>4) return NULL;
    } else if (at < 4 || at >= 2048 || bytes < r->width*r->height*3/2 || bytes > capacity) return NULL;
    if(!r->anchor)r->anchor=av_malloc(capacity);
    if (!r->anchor) return NULL;
    r->step=step;
    r->goal=at;
    r->length=bytes;
    atomic_store(&r->invalid,0);
    atomic_store(&r->filled,-1);
    r->armed=1;
    return r->anchor;
}

API int bc_avc_saved(BCReader *r,int64_t pts)
{
    if(!r || !r->armed || !r->step || atomic_load(&r->invalid))return -1;
    return atomic_load(&r->filled)==pts?r->length:0;
}

API void bc_avc_taken(BCReader *r)
{
    if (r && r->armed && r->step) atomic_store(&r->filled,-1);
}

int bc_reference_mode(const AVCodecContext *ctx)
{
    const BCReader *r=ctx->opaque;
    if(!r || !r->armed)return 0;
    return r->step?1:2;
}

int bc_seed_depth(const AVCodecContext *ctx)
{
    const BCReader *r=ctx->opaque;
    return r && r->armed && !r->step && r->goal>=4 && r->goal<=2048 ? (int)r->goal : -1;
}

int bc_substituted_idr(const AVCodecContext *ctx, const AVFrame *frame)
{
    const BCReader *r=ctx->opaque;
    return r && frame && r->armed && !r->step && r->goal==frame->pts &&
           atomic_load(&r->filled)==r->goal;
}

// Called once per picture before decoding for restore, afterwards for
// capture. Reject reordered references and all unsupported dependencies.
// Action 0 = normal, 1 = parse headers only, 2 = transfer exact state.
int bc_reference(AVCodecContext *ctx,AVFrame *f,int valid,int64_t ref,
                 int capture,int extra,uint8_t **motion)
{
    BCReader *r=ctx->opaque;
    if(!r || !r->armed || !!r->step!=capture)return 0;
    if(atomic_load(&r->invalid))return AVERROR_INVALIDDATA;
    if(!valid || !f || f->pts<0 || f->format!=AV_PIX_FMT_YUV420P ||
       f->width!=r->width || f->height!=r->height || f->crop_top ||
       f->crop_left || f->crop_right || f->crop_bottom || extra<0 ||
       extra>r->width*r->height/2 || (extra && !motion))goto reject;
    int total=r->width*r->height*3/2+extra;
    if(capture){
        if(!f->pts || f->pts%r->step)return 0;
        long long vacant=-1;
        if(!atomic_compare_exchange_strong(&r->filled,&vacant,-2))goto reject;
    }else{
        if(total!=r->length)goto reject;
        if(f->pts<r->goal)return 1;
        if(f->pts>r->goal){
            if(ref<r->goal || ref>=f->pts)goto reject;
            return 0;
        }
    }
    uint8_t *p=r->anchor;
    for(int j=0;j<3;j++){
        int w=j?r->width/2:r->width,h=j?r->height/2:r->height;
        if(!f->data[j] || f->linesize[j]<w)goto reject;
        for(int y=0;y<h;y++,p+=w){
            uint8_t *line=f->data[j]+(size_t)y*f->linesize[j];
            if(capture)memcpy(p,line,w);else memcpy(line,p,w);
        }
    }
    if(extra)*motion=p;
    if(capture)r->length=total;
    if(!extra)atomic_store(&r->filled,f->pts);
    return 2;
reject:
    atomic_store(&r->invalid,1);
    return AVERROR_INVALIDDATA;
}

int bc_motion_done(AVCodecContext *ctx,int64_t pts,int valid)
{
    BCReader *r=ctx->opaque;
    if(!valid){atomic_store(&r->invalid,1);return AVERROR_INVALIDDATA;}
    atomic_store(&r->filled,pts);
    return 0;
}
