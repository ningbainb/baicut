// Copyright (c) BaiCut contributors. MIT. A process-local synchronous
// decoder for the Apple video subtype exposed by the Windows MOV source.
// No installation, machine registration, shell extension or file access.
#include <stdint.h>
#include <windows.h>
#include <initguid.h>
#define COBJMACROS
#include <mfapi.h>
#include <mftransform.h>
#include <mferror.h>
#include <libavcodec/avcodec.h>
#include <libavutil/pixdesc.h>
#include <combaseapi.h>
#include <emmintrin.h>

typedef struct BCMft {
    IMFTransform head;
    LONG refs;
    IMFMediaType *input,*output;
    IMFSample *pending;
    AVCodecContext *decoder;
    AVPacket *packet;
    AVFrame *frame;
    int w,h;
} BCMft;
#define SELF BCMft *s=(BCMft*)self
#define HR static HRESULT STDMETHODCALLTYPE
#define T IMFTransform *self
#define RET(call) do {HRESULT _hr=(call);if(FAILED(_hr))return _hr;}while(0)
#define SUBTYPE(tag) {tag,0x767a,0x494d,{0xb4,0x78,0xf2,0x9d,0x25,0xdc,0x90,0x37}}
static const GUID mov_types[]={
    SUBTYPE(0x6170636e),SUBTYPE(0x61706368),SUBTYPE(0x61706373),SUBTYPE(0x6170636f),
    SUBTYPE(0x61703468),SUBTYPE(0x61703478)
};

static int is_pr(const GUID *g) {
    for (unsigned i=0;i<ARRAYSIZE(mov_types);i++)if(IsEqualGUID(g,&mov_types[i]))return 1;
    return 0;
}
static ULONG STDMETHODCALLTYPE bc_add(T){SELF;return InterlockedIncrement(&s->refs);}
static void flush_pending(BCMft *s){
    if(s->pending){IMFSample_Release(s->pending);s->pending=NULL;}
}
static void reset_codec(BCMft *s){
    avcodec_free_context(&s->decoder);av_packet_free(&s->packet);av_frame_free(&s->frame);
}
static ULONG STDMETHODCALLTYPE bc_release(T){
    SELF;
    LONG left=InterlockedDecrement(&s->refs);
    if(!left) {
        flush_pending(s);
        if(s->input)IMFMediaType_Release(s->input);
        if(s->output)IMFMediaType_Release(s->output);
        reset_codec(s);free(s);
    }
    return left;
}
HR bc_query(T,REFIID request,void **result){
    if(!result)return E_POINTER;
    *result=NULL;
    if(!IsEqualGUID(request,&IID_IUnknown)&&!IsEqualGUID(request,&IID_IMFTransform))return E_NOINTERFACE;
    bc_add(self);*result=self;return S_OK;
}
HR bc_limits(T,DWORD *a,DWORD *b,DWORD *c,DWORD *d){if(!a||!b||!c||!d)return E_POINTER;*a=*b=*c=*d=1;return S_OK;}
HR bc_count(T,DWORD *a,DWORD *b){if(!a||!b)return E_POINTER;*a=*b=1;return S_OK;}
HR bc_ids(T,DWORD a,DWORD *b,DWORD c,DWORD *d){return E_NOTIMPL;}
HR bc_input_info(T,DWORD k,MFT_INPUT_STREAM_INFO *info){
    if(k)return MF_E_INVALIDSTREAMNUMBER;
    if(!info)return E_POINTER;
    *info=(MFT_INPUT_STREAM_INFO){.dwFlags=MFT_INPUT_STREAM_WHOLE_SAMPLES|MFT_INPUT_STREAM_SINGLE_SAMPLE_PER_BUFFER};
    return S_OK;
}
HR bc_output_info(T,DWORD k,MFT_OUTPUT_STREAM_INFO *info){
    SELF;
    if(k)return MF_E_INVALIDSTREAMNUMBER;
    if(!info)return E_POINTER;
    *info=(MFT_OUTPUT_STREAM_INFO){.dwFlags=MFT_OUTPUT_STREAM_WHOLE_SAMPLES|MFT_OUTPUT_STREAM_SINGLE_SAMPLE_PER_BUFFER|
        MFT_OUTPUT_STREAM_FIXED_SAMPLE_SIZE|MFT_OUTPUT_STREAM_PROVIDES_SAMPLES,.cbSize=s->w*s->h*3/2};
    return S_OK;
}
HR bc_attrs(T,IMFAttributes **a){return E_NOTIMPL;}
HR bc_sub_attrs(T,DWORD id,IMFAttributes **a){return E_NOTIMPL;}
HR bc_delete(T,DWORD id){return E_NOTIMPL;}
HR bc_streams(T,DWORD n,DWORD *id){return E_NOTIMPL;}

HR bc_get_type(IMFMediaType *input,const GUID *sub,IMFMediaType **out,int w,int h){
    if(!out)return E_POINTER;
    *out=NULL;
    IMFMediaType *media=NULL;
    RET(MFCreateMediaType(&media));
    HRESULT hr=IMFMediaType_SetGUID(media,&MF_MT_MAJOR_TYPE,&MFMediaType_Video);
    if(SUCCEEDED(hr))hr=IMFMediaType_SetGUID(media,&MF_MT_SUBTYPE,sub);
    if(input&&SUCCEEDED(hr)){
        UINT64 rate=((UINT64)30<<32)+1,aspect=((UINT64)1<<32)+1;
        IMFMediaType_GetUINT64(input,&MF_MT_FRAME_RATE,&rate);
        IMFMediaType_GetUINT64(input,&MF_MT_PIXEL_ASPECT_RATIO,&aspect);
        hr=IMFMediaType_SetUINT64(media,&MF_MT_FRAME_SIZE,((UINT64)w<<32)+(unsigned)h);
        IMFMediaType_SetUINT64(media,&MF_MT_FRAME_RATE,rate);
        IMFMediaType_SetUINT64(media,&MF_MT_PIXEL_ASPECT_RATIO,aspect);
        IMFMediaType_SetUINT32(media,&MF_MT_INTERLACE_MODE,MFVideoInterlace_Progressive);
        IMFMediaType_SetUINT32(media,&MF_MT_FIXED_SIZE_SAMPLES,1);
        IMFMediaType_SetUINT32(media,&MF_MT_SAMPLE_SIZE,w*h*3/2);
        IMFMediaType_SetUINT32(media,&MF_MT_DEFAULT_STRIDE,w);
        IMFMediaType_SetUINT32(media,&MF_MT_ALL_SAMPLES_INDEPENDENT,1);
        IMFMediaType_SetUINT32(media,&MF_MT_VIDEO_PRIMARIES,MFVideoPrimaries_BT709);
        IMFMediaType_SetUINT32(media,&MF_MT_YUV_MATRIX,MFVideoTransferMatrix_BT709);
        IMFMediaType_SetUINT32(media,&MF_MT_TRANSFER_FUNCTION,MFVideoTransFunc_709);
        IMFMediaType_SetUINT32(media,&MF_MT_VIDEO_NOMINAL_RANGE,MFNominalRange_16_235);
    }
    if(FAILED(hr)){IMFMediaType_Release(media);return hr;}
    *out=media;return S_OK;
}
HR bc_inputs(T,DWORD id,DWORD index,IMFMediaType **type){
    if(id)return MF_E_INVALIDSTREAMNUMBER;
    if(index>=ARRAYSIZE(mov_types))return MF_E_NO_MORE_TYPES;
    return bc_get_type(NULL,&mov_types[index],type,0,0);
}
HR bc_outputs(T,DWORD id,DWORD index,IMFMediaType **type){
    SELF;
    if(id)return MF_E_INVALIDSTREAMNUMBER;
    if(!s->input)return MF_E_TRANSFORM_TYPE_NOT_SET;
    if(index)return MF_E_NO_MORE_TYPES;
    return bc_get_type(s->input,&MFVideoFormat_NV12,type,s->w,s->h);
}
HR bc_in(T,DWORD id,IMFMediaType *type,DWORD flags){
    SELF;
    if(id)return MF_E_INVALIDSTREAMNUMBER;
    if(s->pending)return MF_E_TRANSFORM_CANNOT_CHANGE_MEDIATYPE_WHILE_PROCESSING;
    int w=0,h=0;
    if(type) {
        GUID kind,sub;UINT64 size;
        if(FAILED(IMFMediaType_GetGUID(type,&MF_MT_MAJOR_TYPE,&kind))||!IsEqualGUID(&kind,&MFMediaType_Video)||
            FAILED(IMFMediaType_GetGUID(type,&MF_MT_SUBTYPE,&sub))||!is_pr(&sub)||
            FAILED(IMFMediaType_GetUINT64(type,&MF_MT_FRAME_SIZE,&size)))return MF_E_INVALIDMEDIATYPE;
        w=(int)(size>>32);h=(int)size;
        if(w<2||h<2||w>8192||h>8192||((w|h)&1)||(int64_t)w*h>33554432)return MF_E_INVALIDMEDIATYPE;
    }
    if(flags&MFT_SET_TYPE_TEST_ONLY)return S_OK;
    if(type)IMFMediaType_AddRef(type);
    if(s->input)IMFMediaType_Release(s->input);
    if(s->output&&(s->w!=w||s->h!=h)){IMFMediaType_Release(s->output);s->output=NULL;}
    reset_codec(s);s->input=type;s->w=w;s->h=h;return S_OK;
}
HR bc_out(T,DWORD id,IMFMediaType *type,DWORD flags){
    SELF;
    if(id)return MF_E_INVALIDSTREAMNUMBER;
    if(s->pending)return MF_E_TRANSFORM_CANNOT_CHANGE_MEDIATYPE_WHILE_PROCESSING;
    if(type){
        if(!s->input)return MF_E_TRANSFORM_TYPE_NOT_SET;
        GUID sub;UINT64 size;UINT32 stride;
        if(FAILED(IMFMediaType_GetGUID(type,&MF_MT_SUBTYPE,&sub))||!IsEqualGUID(&sub,&MFVideoFormat_NV12)||
          (SUCCEEDED(IMFMediaType_GetUINT64(type,&MF_MT_FRAME_SIZE,&size))&&
            (s->w!=(int)(size>>32)||s->h!=(int)size))||
          (SUCCEEDED(IMFMediaType_GetUINT32(type,&MF_MT_DEFAULT_STRIDE,&stride))&&stride!=(UINT32)s->w))
            return MF_E_INVALIDMEDIATYPE;
    }
    if(flags&MFT_SET_TYPE_TEST_ONLY)return S_OK;
    IMFMediaType *next=NULL;
    if(type)RET(bc_outputs(self,0,0,&next));
    if(s->output)IMFMediaType_Release(s->output);
    s->output=next;
    return S_OK;
}
HR bc_current_in(T,DWORD id,IMFMediaType **type){
    SELF;if(id)return MF_E_INVALIDSTREAMNUMBER;if(!type)return E_POINTER;
    if(!s->input)return MF_E_TRANSFORM_TYPE_NOT_SET;
    IMFMediaType_AddRef(s->input);*type=s->input;return S_OK;
}
HR bc_current_out(T,DWORD id,IMFMediaType **type){
    SELF;if(id)return MF_E_INVALIDSTREAMNUMBER;if(!type)return E_POINTER;
    if(!s->output)return MF_E_TRANSFORM_TYPE_NOT_SET;
    IMFMediaType_AddRef(s->output);*type=s->output;return S_OK;
}
HR bc_istatus(T,DWORD id,DWORD *flags){SELF;if(id)return MF_E_INVALIDSTREAMNUMBER;
    if(!flags)return E_POINTER;*flags=s->pending?0:MFT_INPUT_STATUS_ACCEPT_DATA;return S_OK;}
HR bc_ostatus(T,DWORD *flags){SELF;if(!flags)return E_POINTER;*flags=s->pending?MFT_OUTPUT_STATUS_SAMPLE_READY:0;return S_OK;}
HR bc_bounds(T,LONGLONG a,LONGLONG b){return E_NOTIMPL;}
HR bc_event(T,DWORD id,IMFMediaEvent *e){return E_NOTIMPL;}
HR bc_message(T,MFT_MESSAGE_TYPE op,ULONG_PTR data){
    SELF;
    if(op==MFT_MESSAGE_SET_D3D_MANAGER)return E_NOTIMPL;
    if(op==MFT_MESSAGE_COMMAND_FLUSH||op==MFT_MESSAGE_NOTIFY_END_STREAMING){
        flush_pending(s);
        if(op==MFT_MESSAGE_NOTIFY_END_STREAMING)reset_codec(s);
        else if(s->decoder)avcodec_flush_buffers(s->decoder);
    }
    return S_OK;
}
HR bc_push(T,DWORD id,IMFSample *in,DWORD flags){
    SELF;
    if(id)return MF_E_INVALIDSTREAMNUMBER;
    if(flags)return E_INVALIDARG;
    if(!in)return E_POINTER;
    if(!s->input||!s->output)return MF_E_TRANSFORM_TYPE_NOT_SET;
    if(s->pending)return MF_E_NOTACCEPTING;
    s->pending=in;IMFSample_AddRef(in);
    return S_OK;
}

static HRESULT bc_decode(BCMft *s, IMFMediaBuffer *input, BYTE *out) {
    if(!s->decoder){
        const AVCodec *codec=avcodec_find_decoder(AV_CODEC_ID_PRORES);
        if(!codec)return E_FAIL;
        s->decoder=avcodec_alloc_context3(codec);
        s->packet=av_packet_alloc();s->frame=av_frame_alloc();
        if(!s->decoder||!s->packet||!s->frame){reset_codec(s);return E_OUTOFMEMORY;}
        s->decoder->width=s->w;s->decoder->height=s->h;
        GUID subtype;
        if(SUCCEEDED(IMFMediaType_GetGUID(s->input,&MF_MT_SUBTYPE,&subtype)))
            s->decoder->codec_tag=__builtin_bswap32(subtype.Data1);
        s->decoder->max_pixels=33554432;s->decoder->thread_count=s->w*s->h>2560*1440?6:3;
        s->decoder->thread_type=FF_THREAD_SLICE;
        if(avcodec_open2(s->decoder,codec,NULL)<0){reset_codec(s);return E_FAIL;}
    }
    BYTE *data;DWORD n;
    RET(IMFMediaBuffer_Lock(input,&data,NULL,&n));
    int e=n<8||n>128*1024*1024?AVERROR_INVALIDDATA:av_new_packet(s->packet,n);
    if(e>=0)memcpy(s->packet->data,data,n);
    IMFMediaBuffer_Unlock(input);
    if(e<0)return MF_E_INVALID_STREAM_DATA;
    e=avcodec_send_packet(s->decoder,s->packet);
    av_packet_unref(s->packet);
    if(e<0||avcodec_receive_frame(s->decoder,s->frame)<0)return MF_E_INVALID_STREAM_DATA;
    AVFrame *f=s->frame;
    const AVPixFmtDescriptor *desc=av_pix_fmt_desc_get(f->format);
    if(!desc||f->width!=s->w||f->height!=s->h||desc->nb_components<3||
       desc->comp[0].depth<10||desc->comp[0].depth>12||desc->log2_chroma_h!=0||
       desc->log2_chroma_w>1||!f->data[0]||!f->data[1]||!f->data[2]){
        av_frame_unref(f);return MF_E_INVALIDMEDIATYPE;
    }
    int shift=desc->comp[0].depth-8;
    for(int row=0;row<s->h;row++){
        uint16_t *y=(uint16_t*)(f->data[0]+row*f->linesize[0]);
        int x=0;
        for(;x+16<=s->w;x+=16){
            __m128i a=_mm_srl_epi16(_mm_loadu_si128((const __m128i*)(y+x)),_mm_cvtsi32_si128(shift));
            __m128i b=_mm_srl_epi16(_mm_loadu_si128((const __m128i*)(y+x+8)),_mm_cvtsi32_si128(shift));
            _mm_storeu_si128((__m128i*)(out+x),_mm_packus_epi16(a,b));
        }
        for(;x<s->w;x++)out[x]=(BYTE)(y[x]>>shift);
        out+=s->w;
    }
    for(int row=0;row<s->h;row+=2) {
        const uint16_t *u=(const uint16_t*)(f->data[1]+row*f->linesize[1]);
        const uint16_t *u2=(const uint16_t*)(f->data[1]+(row+1)*f->linesize[1]);
        const uint16_t *v=(const uint16_t*)(f->data[2]+row*f->linesize[2]);
        const uint16_t *v2=(const uint16_t*)(f->data[2]+(row+1)*f->linesize[2]);
        int step=desc->log2_chroma_w?1:2;
        for(int x=0;x<s->w/2;x++){
            int j=x*step;
            out[2*x]=(BYTE)((u[j]+u2[j]+1)>>(shift+1));
            out[2*x+1]=(BYTE)((v[j]+v2[j]+1)>>(shift+1));
        }
        out+=s->w;
    }
    av_frame_unref(f);
    return S_OK;
}
HR bc_pull(T,DWORD flags,DWORD n,MFT_OUTPUT_DATA_BUFFER *out,DWORD *status){
    SELF;
    if(flags||n!=1||!out||!status)return E_INVALIDARG;
    if(!s->input||!s->output)return MF_E_TRANSFORM_TYPE_NOT_SET;
    *status=0;
    if(!s->pending)return MF_E_TRANSFORM_NEED_MORE_INPUT;
    if(out->pSample)return E_INVALIDARG;
    IMFMediaBuffer *input=NULL,*output=NULL;
    IMFSample *picture=NULL;
    HRESULT r=IMFSample_ConvertToContiguousBuffer(s->pending,&input);
    DWORD bytes=s->w*s->h*3/2;
    if(SUCCEEDED(r))r=MFCreateMemoryBuffer(bytes,&output);
    BYTE *dst=NULL;
    if(SUCCEEDED(r))r=IMFMediaBuffer_Lock(output,&dst,NULL,NULL);
    if(SUCCEEDED(r)){
        r=bc_decode(s,input,dst);
        IMFMediaBuffer_Unlock(output);
    }
    if(SUCCEEDED(r))r=IMFMediaBuffer_SetCurrentLength(output,bytes);
    if(SUCCEEDED(r))r=MFCreateSample(&picture);
    if(SUCCEEDED(r))r=IMFSample_AddBuffer(picture,output);
    if(SUCCEEDED(r)){
        LONGLONG pts;
        if(SUCCEEDED(IMFSample_GetSampleTime(s->pending,&pts)))IMFSample_SetSampleTime(picture,pts);
        if(SUCCEEDED(IMFSample_GetSampleDuration(s->pending,&pts)))IMFSample_SetSampleDuration(picture,pts);
        UINT32 flag=0;
        if(SUCCEEDED(IMFSample_GetUINT32(s->pending,&MFSampleExtension_Discontinuity,&flag))&&flag)
            IMFSample_SetUINT32(picture,&MFSampleExtension_Discontinuity,TRUE);
        IMFSample_SetUINT32(picture,&MFSampleExtension_CleanPoint,TRUE);
        out->pSample=picture;out->pEvents=NULL;out->dwStatus=0;
    } else if(picture)IMFSample_Release(picture);
    if(input)IMFMediaBuffer_Release(input);
    if(output)IMFMediaBuffer_Release(output);
    flush_pending(s);
    return r;
}
static IMFTransformVtbl bc_methods={
    bc_query,bc_add,bc_release,bc_limits,bc_count,bc_ids,bc_input_info,bc_output_info,bc_attrs,bc_sub_attrs,bc_sub_attrs,
    bc_delete,bc_streams,bc_inputs,bc_outputs,bc_in,bc_out,bc_current_in,bc_current_out,bc_istatus,bc_ostatus,
    bc_bounds,bc_event,bc_message,bc_push,bc_pull
};
static ULONG STDMETHODCALLTYPE factory_add(IClassFactory *c){return 2;}
static ULONG STDMETHODCALLTYPE factory_release(IClassFactory *c){return 1;}
HR factory_query(IClassFactory *c,REFIID id,void **out){
    if(!out)return E_POINTER;
    *out=NULL;
    if(!IsEqualGUID(id,&IID_IUnknown)&&!IsEqualGUID(id,&IID_IClassFactory))return E_NOINTERFACE;
    *out=c;return S_OK;
}
HR factory_create(IClassFactory *c,IUnknown *outer,REFIID type,void **out) {
    if(outer)return CLASS_E_NOAGGREGATION;
    BCMft *s=calloc(1,sizeof(*s));
    if(!s)return E_OUTOFMEMORY;
    s->head.lpVtbl=&bc_methods;s->refs=1;
    HRESULT r=bc_query(&s->head,type,out);bc_release(&s->head);
    return r;
}
HR factory_lock(IClassFactory *c,BOOL locked){return S_OK;}
static IClassFactoryVtbl factory_methods={factory_query,factory_add,factory_release,factory_create,factory_lock};
static IClassFactory factory={&factory_methods};

__declspec(dllexport) HRESULT bc_pr_register(void) {
    MFT_REGISTER_TYPE_INFO inputs[ARRAYSIZE(mov_types)];
    for(unsigned k=0;k<ARRAYSIZE(mov_types);k++)inputs[k]=(MFT_REGISTER_TYPE_INFO){MFMediaType_Video,mov_types[k]};
    MFT_REGISTER_TYPE_INFO output={MFMediaType_Video,MFVideoFormat_NV12};
    return MFTRegisterLocal(&factory,&MFT_CATEGORY_VIDEO_DECODER,L"BaiCut local ProRes video",
        MFT_ENUM_FLAG_SYNCMFT,ARRAYSIZE(inputs),inputs,1,&output);
}
