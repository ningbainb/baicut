// BaiCut, MIT. One request, one owned codec context. The boundary map is
// synchronized through FFmpeg's picture progress, never shared across seeks.
#ifndef BAICUT_SEEK_PREFIX_H
#define BAICUT_SEEK_PREFIX_H
#include <stdatomic.h>
#define BC_ROWS 6
#define BC_FRONT (BC_ROWS*2)
typedef struct BCSeekPrefix {
    int w,h,count,submitted;
    int decoded; // next expected picture before the first certified full picture
    atomic_int full,bad; // zero: partial, negative: in flight, positive: proven
    int previous[BC_ROWS];
    uint64_t safe[BC_ROWS*4];
} BCSeekPrefix;
#endif
