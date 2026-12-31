// Private to the optional decoder DLL. A pooled picture has two maps of
// pixel origins. Unchanged blocks can reuse pixels already in that *same*
// allocation after the codec releases and reuses it. There are no references
// to retired pictures, no pixel hashes, and no cross-seek cache hit.
#include <stdatomic.h>
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>

static void bc_release_pages(void *opaque, uint8_t *data)
{
    (void)opaque;
    VirtualFree(data, 0, MEM_RELEASE);
}

// VirtualAlloc returns zero-initialized pages. Let each worker touch
// its own rows during reconstruction, avoiding a full-picture memset
// in the serialized setup of every frame immediately after an idle trim.
static AVBufferRef *bc_allocate_picture(size_t bytes)
{
    if (bytes < 4*1024*1024) return av_buffer_allocz(bytes);
    uint8_t *data = VirtualAlloc(NULL, bytes, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE);
    if (!data) return NULL;
    AVBufferRef *ref = av_buffer_create(data, bytes, bc_release_pages, NULL, 0);
    if (!ref) VirtualFree(data, 0, MEM_RELEASE);
    return ref;
}

typedef struct BCPlanes {
    AVBufferPool *pool;
    int width, height, pitch, rows, cols, map_bytes, payload;
    size_t plane[3], size;
    atomic_uint serial;
} BCPlanes;

static int bc_planes_init(BCPlanes *a, int width, int height, int track_skips)
{
    if ((width|height)&15) return 0;
    a->width=width; a->height=height;
    a->pitch=(width+127)&~127;
    a->rows=((height+31)&~31)+4;
    a->cols=width/16;
    a->map_bytes=track_skips?((a->cols*(height/16)*4+63)&~63):0;
    a->payload=64+2*a->map_bytes;
    a->plane[0]=a->payload;
    a->plane[1]=a->plane[0]+a->pitch*a->rows+64;
    a->plane[2]=a->plane[1]+a->pitch*a->rows/4+64;
    a->size=a->plane[2]+a->pitch*a->rows/4+64;
    atomic_init(&a->serial,1);
    a->pool=av_buffer_pool_init(a->size,bc_allocate_picture);
    return a->pool!=NULL;
}

static int bc_get_picture(AVCodecContext *ctx, AVFrame *pic, int flags)
{
    BCPlanes *a=ctx->opaque;
    if(!a || !a->pool || pic->format!=AV_PIX_FMT_YUV420P ||
       pic->width!=a->width || pic->height!=a->height)
        return avcodec_default_get_buffer2(ctx,pic,flags);

    int w=pic->width,h=pic->height,align[AV_NUM_DATA_POINTERS]={0};
    avcodec_align_dimensions2(ctx,&w,&h,align);
    if(w>a->pitch || h>a->rows || align[0]>64 || align[1]>64 || align[2]>64)
        return avcodec_default_get_buffer2(ctx,pic,flags);
    uint32_t serial=atomic_fetch_add_explicit(&a->serial,1,memory_order_relaxed);
    if(!serial || serial>=UINT32_MAX-1)return AVERROR_INVALIDDATA;
    AVBufferRef *buffer=av_buffer_pool_get(a->pool);
    if(!buffer)return AVERROR(ENOMEM);
    pic->buf[0]=buffer;
    pic->extended_data=pic->data;
    for(int i=0;i<3;i++){
        pic->linesize[i]=i?a->pitch/2:a->pitch;
        pic->data[i]=buffer->data+a->plane[i];
    }
    if(!a->map_bytes)return 0;
    // A freshly reconstructed block is unique. A P-skip run will replace
    // that identity with its reference's identity after the row wait.
    uint32_t *toggle=(uint32_t*)buffer->data;
    *toggle^=1;
    uint32_t *map=(uint32_t*)(buffer->data+64+*toggle*a->map_bytes);
    for(int n=0;n<a->map_bytes/4;n++)map[n]=serial;
    return 0;
}

static uint8_t *bc_picture_buffer(const BCPlanes *a,const AVFrame *pic)
{
    if(!pic->buf[0] || pic->buf[0]->size!=a->size || pic->width!=a->width || pic->height!=a->height)
        return NULL;
    uint8_t *base=pic->buf[0]->data;
    for(int i=0;i<3;i++)
        if(pic->data[i]!=base+a->plane[i] || pic->linesize[i]!=(i?a->pitch/2:a->pitch))return NULL;
    return base;
}

// Trim only byte-identical ends of a known zero-motion strip. An identity
// is tied to its allocation. No shortcut for a different layout or allocator.
void bc_trim_strip(AVCodecContext *ctx,AVFrame *dst,const AVFrame *ref,int *first,int y,int *length)
{
    const BCPlanes *a=ctx->opaque;
    int x=*first,count=*length;
    if(ctx->get_buffer2!=bc_get_picture || !a || !a->map_bytes || x<0 || y<0 || count<1 ||
       x+count>a->cols || y>=a->height/16)return;
    uint8_t *to=bc_picture_buffer(a,dst);
    uint8_t *from=bc_picture_buffer(a,ref);
    if(!to || !from || to==from)return;
    unsigned current=*(uint32_t*)to,source=*(uint32_t*)from;
    if(current>1 || source>1)return;
    int offset=64+(x+y*a->cols)*4;
    uint8_t *old=to+offset+(1-current)*a->map_bytes;
    uint8_t *next=to+offset+current*a->map_bytes;
    uint8_t *input=from+offset+source*a->map_bytes;
    memcpy(next,input,count*4);
    if(!memcmp(old,input,count*4)){*length=0;return;}
    int lo=0,hi=count;
    const uint32_t *last=(const uint32_t*)old,*incoming=(const uint32_t*)input;
    while(lo<hi && last[lo]==incoming[lo])++lo;
    while(hi>lo && last[hi-1]==incoming[hi-1])--hi;
    *first=x+lo;
    *length=hi-lo;
}
