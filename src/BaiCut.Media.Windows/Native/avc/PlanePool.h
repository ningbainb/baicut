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
    // A HEVC origin covers a full 32x32 CTU. Using a separate map on
    // each side of the toggle keeps the previous allocation intact.
    int entries=track_skips?a->cols*(height/16):((width+31)/32)*((height+31)/32);
    a->map_bytes=(entries*4+63)&~63;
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

int bc_hevc_origins(AVCodecContext *ctx, AVFrame *dst, const AVFrame *ref,
                    uint32_t **old, uint32_t **next, const uint32_t **source)
{
    const BCPlanes *a=ctx->opaque;
    if(ctx->get_buffer2!=bc_get_picture || !a || !a->map_bytes ||
       ctx->codec_id!=AV_CODEC_ID_HEVC || !dst || !ref)return 0;
    uint8_t *to=bc_picture_buffer(a,dst);
    uint8_t *from=bc_picture_buffer(a,ref);
    if(!to || !from || to==from)return 0;
    unsigned current=*(uint32_t*)to,input=*(uint32_t*)from;
    if(current>1 || input>1)return 0;
    *old=(uint32_t*)(to+64+(1-current)*a->map_bytes);
    *next=(uint32_t*)(to+64+current*a->map_bytes);
    *source=(const uint32_t*)(from+64+input*a->map_bytes);
    return 1;
}

// Return the two per-allocation origin rows to the CAVLC raster. The
// first block was already reconstructed by the normal zero-motion path.
int bc_avc_strip(AVCodecContext *ctx,AVFrame *dst,const AVFrame *ref,int x,int y,int count,
                 const uint32_t **prior,const uint32_t **incoming)
{
    const BCPlanes *a=ctx->opaque;
    if(ctx->get_buffer2!=bc_get_picture || !a || !a->map_bytes || x<1 || y<0 || count<1 ||
       x+count>a->cols || y>=a->height/16)return 0;
    uint8_t *to=bc_picture_buffer(a,dst);
    uint8_t *from=bc_picture_buffer(a,ref);
    if(!to || !from || to==from)return 0;
    unsigned current=*(uint32_t*)to,source=*(uint32_t*)from;
    if(current>1 || source>1)return 0;
    int offset=64+(x+y*a->cols)*4;
    uint8_t *old=to+offset+(1-current)*a->map_bytes;
    uint8_t *next=to+offset+current*a->map_bytes;
    uint8_t *input=from+offset+source*a->map_bytes;
    memcpy(next-4,input-4,(count+1)*4);
    *prior=(const uint32_t*)old;
    *incoming=(const uint32_t*)input;
    return 1;
}
