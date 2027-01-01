// BaiCut, MIT. Compiled within libavcodec/hevc/cabac.c. Only used when
// the left neighbour is a whole zero-motion skip. Read the actual upper
// context for each split and skip flag. Merge candidate 0 is the left
// neighbour. A non-matching block returns to the original parser before
// its first bin. No bitstream pattern or byte count implies a match.
int bc_hevc_skip_bins(HEVCLocalContext *lc, int limit, const uint8_t *depth, const uint8_t *top);
int bc_hevc_skip_bins(HEVCLocalContext *lc, int limit, const uint8_t *depth, const uint8_t *top)
{
    uint8_t *merge = &lc->cabac_state[MERGE_IDX_OFFSET];
    int has_index = lc->parent->sh.max_num_merge_cand > 1;
    int n = 0;
    while (n < limit) {
        uint8_t *split = &lc->cabac_state[SPLIT_CODING_UNIT_FLAG_OFFSET+(depth && depth[2*n])];
        uint8_t *skip  = &lc->cabac_state[SKIP_FLAG_OFFSET+1+(top && top[2*n])];
        CABACContext before = lc->cc;
        uint8_t a = *split, b = *skip, c = *merge;
        // Common screen case: all bins choose the most probable symbol
        // without renormalizing between bins. The arithmetic ranges are
        // nested. A code strictly below the final boundary selects all
        // of them and the non-terminating symbol. Otherwise decode as usual.
        if ((before.low&CABAC_MASK) && !(a&1) && (b&1) && (!has_index || !(c&1))) {
            int range=before.range;
            range-=ff_h264_lps_range[2*(range&0xc0)+a];
            range-=ff_h264_lps_range[2*(range&0xc0)+b];
            if(has_index)range-=ff_h264_lps_range[2*(range&0xc0)+c];
            if(range>=256 && before.low<(range-2)<<(CABAC_BITS+1)) {
                *split=ff_h264_mlps_state[128+a];
                *skip=ff_h264_mlps_state[128+b];
                if(has_index)*merge=ff_h264_mlps_state[128+c];
                lc->cc.range=range-2;
                renorm_cabac_decoder_once(&lc->cc);
                ++n;
                continue;
            }
        }
        if (get_cabac(&lc->cc, split) || !get_cabac(&lc->cc, skip) ||
            (has_index && get_cabac(&lc->cc, merge)) ||
            get_cabac_terminate(&lc->cc)) {
            *split = a;
            *skip = b;
            *merge = c;
            lc->cc = before;
            break;
        }
        ++n;
    }
    return n;
}
