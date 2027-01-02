// Copyright (c) BaiCut contributors. MIT. See third_party/ffmpeg.
// Recording side of the replaceable LGPL component. No command interpreter,
// protocol discovery, temporary raw video, network access or second encode.
#include <libavformat/avformat.h>
#include <libavutil/opt.h>
#include <libavutil/channel_layout.h>
#include <tmmintrin.h>

typedef struct BCProRes {
    AVFormatContext *mux;
    AVCodecContext *encoder;
    AVStream *video, *audio;
    AVFrame *image;
    AVPacket *packet;
    int header;
    int64_t sample;
} BCProRes;

API int bc_pr_available(void) {
    return avcodec_find_encoder_by_name("prores_aw") != NULL && av_guess_format("mov",NULL,NULL)!=NULL;
}

static int bc_write_intra(BCProRes *s, AVFrame *frame) {
    int err=avcodec_send_frame(s->encoder,frame);
    if (err < 0) return err;
    AVPacket *pkt=s->packet;
    while ((err=avcodec_receive_packet(s->encoder,pkt))>=0) {
        av_packet_rescale_ts(pkt,s->encoder->time_base,s->video->time_base);
        pkt->stream_index=s->video->index;
        pkt->flags|=AV_PKT_FLAG_KEY;
        err=av_interleaved_write_frame(s->mux,pkt);
        av_packet_unref(pkt);
        if (err<0) return err;
    }
    return (err==AVERROR(EAGAIN)||err==AVERROR_EOF)?0:err;
}

API int bc_pr_close(BCProRes *s) {
    if (!s) return 0;
    int err=0;
    if (s->header) {
        err=bc_write_intra(s,NULL);
        int trailer=av_write_trailer(s->mux);
        if (err>=0) err=trailer;
    }
    if (s->mux) {
        if(s->mux->pb) {
            if (err>=0 && s->mux->pb->error<0) err=s->mux->pb->error;
            int close=avio_closep(&s->mux->pb);
            if (err>=0) err=close;
        }
        avformat_free_context(s->mux);
    }
    av_packet_free(&s->packet);
    av_frame_free(&s->image);
    avcodec_free_context(&s->encoder);
    free(s);
    return err;
}

API int bc_pr_open(const char *filename,int w,int h,int fps,int audio,int threads,BCProRes **out) {
    if(!filename||!out||w<64||h<64||(w|h)&1||w>8192||h>8192||(int64_t)w*h>33554432||
       (fps!=30&&fps!=60)||threads<1||threads>8)return AVERROR(EINVAL);
    *out=NULL;
    int err=AVERROR(ENOMEM);
    BCProRes *s=calloc(1,sizeof(*s));
    if (!s)return err;
    const AVCodec *codec=avcodec_find_encoder_by_name("prores_aw");
    if(!codec){err=AVERROR_ENCODER_NOT_FOUND;goto fail;}
    s->encoder=avcodec_alloc_context3(codec);
    s->image=av_frame_alloc();
    s->packet=av_packet_alloc();
    if(!s->encoder||!s->image||!s->packet)goto fail;
    err=avformat_alloc_output_context2(&s->mux,NULL,"mov",filename);
    if(err<0)goto fail;
    s->video=avformat_new_stream(s->mux,NULL);
    if(!s->video){err=AVERROR(ENOMEM);goto fail;}
    AVCodecContext *enc=s->encoder;
    enc->profile=AV_PROFILE_PRORES_STANDARD;
    enc->width=w;enc->height=h;
    enc->pix_fmt=AV_PIX_FMT_YUV422P10LE;
    enc->time_base=(AVRational){1,90000};
    enc->framerate=(AVRational){fps,1};
    enc->sample_aspect_ratio=(AVRational){1,1};
    enc->colorspace=AVCOL_SPC_BT709;
    enc->color_range=AVCOL_RANGE_MPEG;
    enc->color_primaries=AVCOL_PRI_BT709;
    enc->color_trc=AVCOL_TRC_BT709;
    enc->thread_count=threads;enc->thread_type=FF_THREAD_FRAME;
    enc->flags|=AV_CODEC_FLAG_FRAME_DURATION;
    if(s->mux->oformat->flags&AVFMT_GLOBALHEADER)enc->flags|=AV_CODEC_FLAG_GLOBAL_HEADER;
    if ((err=avcodec_open2(enc,codec,NULL))<0)goto fail;
    s->video->time_base=enc->time_base;
    s->video->avg_frame_rate=enc->framerate;
    if((err=avcodec_parameters_from_context(s->video->codecpar,enc))<0)goto fail;
    if(audio){
        s->audio=avformat_new_stream(s->mux,NULL);
        if(!s->audio){err=AVERROR(ENOMEM);goto fail;}
        s->audio->time_base=(AVRational){1,48000};
        AVCodecParameters *a=s->audio->codecpar;
        a->codec_type=AVMEDIA_TYPE_AUDIO;a->codec_id=AV_CODEC_ID_PCM_S16LE;
        a->sample_rate=48000;a->bits_per_coded_sample=16;a->bits_per_raw_sample=16;
        a->bit_rate=1536000;a->format=AV_SAMPLE_FMT_S16;a->block_align=4;
        av_channel_layout_default(&a->ch_layout,2);
    }
    s->image->format=enc->pix_fmt;
    s->image->width=w;s->image->height=h;
    s->image->color_range=enc->color_range;s->image->colorspace=enc->colorspace;
    s->image->color_trc=enc->color_trc;s->image->color_primaries=enc->color_primaries;
    if((err=av_frame_get_buffer(s->image,32))<0)goto fail;
    if((err=avio_open(&s->mux->pb,filename,AVIO_FLAG_READ_WRITE))<0)goto fail;
    // Write recoverable fragments while recording, close to ordinary MOV.
    AVDictionary *options=NULL;
    av_dict_set(&options,"movflags","+hybrid_fragmented",0);
    av_dict_set(&options,"frag_duration","2000000",0);
    av_dict_set(&options,"video_track_timescale","90000",0);
    err=avformat_write_header(s->mux,&options);
    av_dict_free(&options);
    if(err<0)goto fail;
    s->header=1;
    *out=s;
    return 0;
fail:
    bc_pr_close(s);
    return err;
}

// Full range SDR BGRA from WGC to studio BT.709 using 10-bit arithmetic.
// Horizontal chroma pairs, no vertical subsampling or NV12 intermediate.
__attribute__((target("ssse3")))
static inline __m128i bc_dot4(__m128i bgra,__m128i coefficients) {
    __m128i z=_mm_setzero_si128();
    return _mm_hadd_epi32(_mm_madd_epi16(_mm_unpacklo_epi8(bgra,z),coefficients),
                          _mm_madd_epi16(_mm_unpackhi_epi8(bgra,z),coefficients));
}
__attribute__((target("ssse3")))
static void bc_pr_convert(AVFrame *dst,const uint8_t *input,int stride) {
    const __m128i ky=_mm_set_epi16(0,748,2516,254,0,748,2516,254);
    const __m128i ku=_mm_set_epi16(0,-412,-1387,1799,0,-412,-1387,1799);
    const __m128i kv=_mm_set_epi16(0,1799,-1634,-165,0,1799,-1634,-165);
    const __m128i yo=_mm_set1_epi32((64<<10)+512);
    const __m128i co=_mm_set1_epi32((512<<11)+1024);
    for(int row=0;row<dst->height;row++,input+=stride){
        uint16_t *y=(uint16_t*)(dst->data[0]+row*dst->linesize[0]);
        uint16_t *u=(uint16_t*)(dst->data[1]+row*dst->linesize[1]);
        uint16_t *v=(uint16_t*)(dst->data[2]+row*dst->linesize[2]);
        int x=0;
        for(;x+8<=dst->width;x+=8){
            __m128i l=_mm_loadu_si128((const __m128i*)(input+4*x));
            __m128i r=_mm_loadu_si128((const __m128i*)(input+4*x+16));
            __m128i y0=_mm_srli_epi32(_mm_add_epi32(bc_dot4(l,ky),yo),10);
            __m128i y1=_mm_srli_epi32(_mm_add_epi32(bc_dot4(r,ky),yo),10);
            _mm_storeu_si128((__m128i*)(y+x),_mm_packs_epi32(y0,y1));
            __m128i a=_mm_srli_epi32(_mm_add_epi32(_mm_hadd_epi32(bc_dot4(l,ku),bc_dot4(r,ku)),co),11);
            __m128i b=_mm_srli_epi32(_mm_add_epi32(_mm_hadd_epi32(bc_dot4(l,kv),bc_dot4(r,kv)),co),11);
            __m128i uv=_mm_packs_epi32(a,b);
            _mm_storel_epi64((__m128i*)(u+x/2),uv);
            _mm_storel_epi64((__m128i*)(v+x/2),_mm_srli_si128(uv,8));
        }
        for(;x<dst->width;x+=2){
            const uint8_t *p=input+4*x;
            for(int j=0;j<2;j++)
                y[x+j]=64+((254*p[j*4]+2516*p[j*4+1]+748*p[j*4+2]+512)>>10);
            int b=p[0]+p[4],g=p[1]+p[5],r=p[2]+p[6];
            u[x/2]=512+((1799*b-1387*g-412*r+1024)>>11);
            v[x/2]=512+((-165*b-1634*g+1799*r+1024)>>11);
        }
    }
}

API int bc_pr_picture(BCProRes *s,const uint8_t *input,int stride,int64_t stamp,int64_t duration) {
    if(!s||!s->header||!input||stride<s->image->width*4||stamp<0||duration<=0)return AVERROR(EINVAL);
    int status=av_frame_make_writable(s->image);
    if(status<0)return status;
    bc_pr_convert(s->image,input,stride);
    s->image->pts=av_rescale(stamp,90000,10000000);
    s->image->duration=av_rescale(stamp+duration,90000,10000000)-s->image->pts;
    if (s->image->duration<1)s->image->duration=1;
    return bc_write_intra(s,s->image);
}

API int bc_pr_audio(BCProRes *s,const uint8_t *data,int bytes) {
    if(!s||!s->audio||!data||bytes<=0||bytes>4*48000*2||bytes%4)return AVERROR(EINVAL);
    AVPacket *p=s->packet;
    int err=av_new_packet(p,bytes);
    if(err<0)return err;
    memcpy(p->data,data,bytes);
    p->stream_index=s->audio->index;
    p->flags=AV_PKT_FLAG_KEY;
    p->pts=p->dts=s->sample;
    p->duration=bytes/4;
    s->sample+=p->duration;
    av_packet_rescale_ts(p,(AVRational){1,48000},s->audio->time_base);
    err=av_interleaved_write_frame(s->mux,p);
    av_packet_unref(p);
    return err;
}
