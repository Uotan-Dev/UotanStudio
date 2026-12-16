/*
 * LoongArch64 vector kernels for UotanStudio.Hash.Simd.
 *
 * LSX (128-bit) and LASX (256-bit), integer only. Every routine is a leaf
 * function, position independent (no literal pools, no absolute addresses) so
 * its .text bytes can be copied to an executable page at run time. Arguments
 * follow the LP64D ABI: a0/r4, a1/r5, a2/r6; return value in a0.
 *
 * The managed wrapper peels byte heads until both pointers are naturally
 * aligned and hands the native kernels a length that is a multiple of the
 * register width, so no unaligned vector access ever happens here.
 *
 * Kernels (the 256 forms process 32 bytes or 16 words per iteration, the 128
 * forms 16 bytes or 8 words):
 *   la256_xor / la128_xor       (uint8_t *dst, const uint8_t *src, size_t n)
 *   la256_xor_const / la128_xor_const (uint8_t *dst, uint8_t value, size_t n)
 *   la256_sum / la128_sum       (const uint8_t *src, size_t n) -> uint32
 *   la256_xor_fold / la128_xor_fold (const uint16_t *src, size_t nwords) -> uint16
 *   la256_sum_words32 / la128_sum_words32 (const uint32_t *src, size_t nwords) -> uint32
 *   la256_add_bytes / la128_add_bytes, la256_sub_bytes / la128_sub_bytes
 *                                   (uint8_t *dst, const uint8_t *src, size_t n)
 *   la256_adler32 / la128_adler32   (const uint8_t *src, size_t n, uint32_t a,
 *                                    uint32_t b, const uint8_t *weights32, uint32_t *out)
 *   la256_gf_mul_xor / la128_gf_mul_xor
 *                                   (uint8_t *dst, const uint8_t *src, const uint8_t *low32,
 *                                    const uint8_t *high32, size_t n)
 *
 * The machine code bytes embedded in the managed emitters are produced from
 * this file with the native GNU as on a LoongArch64 host (default flags; the
 * assembler accepts x-prefixed LASX and v-prefixed LSX forms out of the box)
 * followed by objcopy -O binary --only-section=.text.
 */

    .text

/* ---- LASX (256-bit) ---- */

    .globl la256_xor
la256_xor:
1:  addi.d $t8, $zero, 32
    bltu $a2, $t8, 2f
    xvld $xr0, $a0, 0
    xvld $xr1, $a1, 0
    xvxor.v $xr0, $xr0, $xr1
    xvst $xr0, $a0, 0
    addi.d $a0, $a0, 32
    addi.d $a1, $a1, 32
    addi.d $a2, $a2, -32
    b 1b
2:  jr $ra

    .globl la256_xor_const
la256_xor_const:
    xvreplgr2vr.b $xr3, $a1
1:  addi.d $t8, $zero, 32
    bltu $a2, $t8, 2f
    xvld $xr0, $a0, 0
    xvxor.v $xr0, $xr0, $xr3
    xvst $xr0, $a0, 0
    addi.d $a0, $a0, 32
    addi.d $a2, $a2, -32
    b 1b
2:  jr $ra

/* Sum of bytes: interleave with zero vectors to widen b -> h -> w, keeping
 * four w-lane accumulators; the lanes are folded with scalar extraction once
 * after the loop. */
    .globl la256_sum
la256_sum:
    xvreplgr2vr.b $xr24, $zero
    xvreplgr2vr.w $xr8, $zero
    xvreplgr2vr.w $xr9, $zero
    xvreplgr2vr.w $xr10, $zero
    xvreplgr2vr.w $xr11, $zero
1:  addi.d $t8, $zero, 32
    bltu $a1, $t8, 2f
    xvld $xr0, $a0, 0
    xvilvl.b $xr2, $xr24, $xr0
    xvilvh.b $xr3, $xr24, $xr0
    xvilvl.h $xr4, $xr24, $xr2
    xvilvh.h $xr5, $xr24, $xr2
    xvilvl.h $xr6, $xr24, $xr3
    xvilvh.h $xr7, $xr24, $xr3
    xvadd.w $xr8, $xr8, $xr4
    xvadd.w $xr9, $xr9, $xr5
    xvadd.w $xr10, $xr10, $xr6
    xvadd.w $xr11, $xr11, $xr7
    addi.d $a0, $a0, 32
    addi.d $a1, $a1, -32
    b 1b
2:  xvadd.w $xr8, $xr8, $xr10
    xvadd.w $xr9, $xr9, $xr11
    xvpickve2gr.w $t0, $xr8, 0
    xvpickve2gr.w $t1, $xr8, 1
    xvpickve2gr.w $t2, $xr8, 2
    xvpickve2gr.w $t3, $xr8, 3
    xvpickve2gr.w $t4, $xr8, 4
    xvpickve2gr.w $t5, $xr8, 5
    xvpickve2gr.w $t6, $xr8, 6
    xvpickve2gr.w $t7, $xr8, 7
    add.d $a0, $t0, $t1
    add.d $a0, $a0, $t2
    add.d $a0, $a0, $t3
    add.d $a0, $a0, $t4
    add.d $a0, $a0, $t5
    add.d $a0, $a0, $t6
    add.d $a0, $a0, $t7
    xvpickve2gr.w $t0, $xr9, 0
    xvpickve2gr.w $t1, $xr9, 1
    xvpickve2gr.w $t2, $xr9, 2
    xvpickve2gr.w $t3, $xr9, 3
    xvpickve2gr.w $t4, $xr9, 4
    xvpickve2gr.w $t5, $xr9, 5
    xvpickve2gr.w $t6, $xr9, 6
    xvpickve2gr.w $t7, $xr9, 7
    add.d $a0, $a0, $t0
    add.d $a0, $a0, $t1
    add.d $a0, $a0, $t2
    add.d $a0, $a0, $t3
    add.d $a0, $a0, $t4
    add.d $a0, $a0, $t5
    add.d $a0, $a0, $t6
    add.d $a0, $a0, $t7
    jr $ra

/* XOR-fold of native 16-bit words. */
    .globl la256_xor_fold
la256_xor_fold:
    xvreplgr2vr.h $xr4, $zero
1:  addi.d $t8, $zero, 16
    bltu $a1, $t8, 2f
    xvld $xr0, $a0, 0
    xvxor.v $xr4, $xr4, $xr0
    addi.d $a0, $a0, 32
    addi.d $a1, $a1, -16
    b 1b
2:  /* PICKVE2GR has no .h form: extract each w lane and split the two h
     * halves with bstrpick. */
    xvpickve2gr.w $t0, $xr4, 0
    bstrpick.w $t1, $t0, 15, 0
    bstrpick.w $t2, $t0, 31, 16
    xor $a0, $t1, $t2
    xvpickve2gr.w $t0, $xr4, 1
    bstrpick.w $t1, $t0, 15, 0
    bstrpick.w $t2, $t0, 31, 16
    xor $a0, $a0, $t1
    xor $a0, $a0, $t2
    xvpickve2gr.w $t0, $xr4, 2
    bstrpick.w $t1, $t0, 15, 0
    bstrpick.w $t2, $t0, 31, 16
    xor $a0, $a0, $t1
    xor $a0, $a0, $t2
    xvpickve2gr.w $t0, $xr4, 3
    bstrpick.w $t1, $t0, 15, 0
    bstrpick.w $t2, $t0, 31, 16
    xor $a0, $a0, $t1
    xor $a0, $a0, $t2
    xvpickve2gr.w $t0, $xr4, 4
    bstrpick.w $t1, $t0, 15, 0
    bstrpick.w $t2, $t0, 31, 16
    xor $a0, $a0, $t1
    xor $a0, $a0, $t2
    xvpickve2gr.w $t0, $xr4, 5
    bstrpick.w $t1, $t0, 15, 0
    bstrpick.w $t2, $t0, 31, 16
    xor $a0, $a0, $t1
    xor $a0, $a0, $t2
    xvpickve2gr.w $t0, $xr4, 6
    bstrpick.w $t1, $t0, 15, 0
    bstrpick.w $t2, $t0, 31, 16
    xor $a0, $a0, $t1
    xor $a0, $a0, $t2
    xvpickve2gr.w $t0, $xr4, 7
    bstrpick.w $t1, $t0, 15, 0
    bstrpick.w $t2, $t0, 31, 16
    xor $a0, $a0, $t1
    xor $a0, $a0, $t2
    jr $ra

/* ---- LSX (128-bit) ---- */

    .globl la128_xor
la128_xor:
1:  addi.d $t8, $zero, 16
    bltu $a2, $t8, 2f
    vld $vr0, $a0, 0
    vld $vr1, $a1, 0
    vxor.v $vr0, $vr0, $vr1
    vst $vr0, $a0, 0
    addi.d $a0, $a0, 16
    addi.d $a1, $a1, 16
    addi.d $a2, $a2, -16
    b 1b
2:  jr $ra

    .globl la128_xor_const
la128_xor_const:
    vreplgr2vr.b $vr3, $a1
1:  addi.d $t8, $zero, 16
    bltu $a2, $t8, 2f
    vld $vr0, $a0, 0
    vxor.v $vr0, $vr0, $vr3
    vst $vr0, $a0, 0
    addi.d $a0, $a0, 16
    addi.d $a2, $a2, -16
    b 1b
2:  jr $ra

    .globl la128_sum
la128_sum:
    vreplgr2vr.b $vr24, $zero
    vreplgr2vr.w $vr8, $zero
    vreplgr2vr.w $vr9, $zero
    vreplgr2vr.w $vr10, $zero
    vreplgr2vr.w $vr11, $zero
1:  addi.d $t8, $zero, 16
    bltu $a1, $t8, 2f
    vld $vr0, $a0, 0
    vilvl.b $vr2, $vr24, $vr0
    vilvh.b $vr3, $vr24, $vr0
    vilvl.h $vr4, $vr24, $vr2
    vilvh.h $vr5, $vr24, $vr2
    vilvl.h $vr6, $vr24, $vr3
    vilvh.h $vr7, $vr24, $vr3
    vadd.w $vr8, $vr8, $vr4
    vadd.w $vr9, $vr9, $vr5
    vadd.w $vr10, $vr10, $vr6
    vadd.w $vr11, $vr11, $vr7
    addi.d $a0, $a0, 16
    addi.d $a1, $a1, -16
    b 1b
2:  vadd.w $vr8, $vr8, $vr10
    vadd.w $vr9, $vr9, $vr11
    vpickve2gr.w $t0, $vr8, 0
    vpickve2gr.w $t1, $vr8, 1
    vpickve2gr.w $t2, $vr8, 2
    vpickve2gr.w $t3, $vr8, 3
    add.d $a0, $t0, $t1
    add.d $a0, $a0, $t2
    add.d $a0, $a0, $t3
    vpickve2gr.w $t0, $vr9, 0
    vpickve2gr.w $t1, $vr9, 1
    vpickve2gr.w $t2, $vr9, 2
    vpickve2gr.w $t3, $vr9, 3
    add.d $a0, $a0, $t0
    add.d $a0, $a0, $t1
    add.d $a0, $a0, $t2
    add.d $a0, $a0, $t3
    jr $ra

    .globl la128_xor_fold
la128_xor_fold:
    vreplgr2vr.h $vr4, $zero
1:  addi.d $t8, $zero, 8
    bltu $a1, $t8, 2f
    vld $vr0, $a0, 0
    vxor.v $vr4, $vr4, $vr0
    addi.d $a0, $a0, 16
    addi.d $a1, $a1, -8
    b 1b
2:  vpickve2gr.w $t0, $vr4, 0
    bstrpick.w $t1, $t0, 15, 0
    bstrpick.w $t2, $t0, 31, 16
    xor $a0, $t1, $t2
    vpickve2gr.w $t0, $vr4, 1
    bstrpick.w $t1, $t0, 15, 0
    bstrpick.w $t2, $t0, 31, 16
    xor $a0, $a0, $t1
    xor $a0, $a0, $t2
    vpickve2gr.w $t0, $vr4, 2
    bstrpick.w $t1, $t0, 15, 0
    bstrpick.w $t2, $t0, 31, 16
    xor $a0, $a0, $t1
    xor $a0, $a0, $t2
    vpickve2gr.w $t0, $vr4, 3
    bstrpick.w $t1, $t0, 15, 0
    bstrpick.w $t2, $t0, 31, 16
    xor $a0, $a0, $t1
    xor $a0, $a0, $t2
    jr $ra

/* Sum of 32-bit words modulo 2^32. LASX consumes eight words per
 * iteration, LSX four; the lane accumulators are folded once at the end. */
    .globl la256_sum_words32
la256_sum_words32:
    xvreplgr2vr.w $xr16, $zero
1:  addi.d $t8, $zero, 8
    bltu $a1, $t8, 2f
    xvld $xr0, $a0, 0
    xvadd.w $xr16, $xr16, $xr0
    addi.d $a0, $a0, 32
    addi.d $a1, $a1, -8
    b 1b
2:  xvpickve2gr.w $t0, $xr16, 0
    xvpickve2gr.w $t1, $xr16, 1
    xvpickve2gr.w $t2, $xr16, 2
    xvpickve2gr.w $t3, $xr16, 3
    xvpickve2gr.w $t4, $xr16, 4
    xvpickve2gr.w $t5, $xr16, 5
    xvpickve2gr.w $t6, $xr16, 6
    xvpickve2gr.w $t7, $xr16, 7
    add.w $a0, $t0, $t1
    add.w $a0, $a0, $t2
    add.w $a0, $a0, $t3
    add.w $a0, $a0, $t4
    add.w $a0, $a0, $t5
    add.w $a0, $a0, $t6
    add.w $a0, $a0, $t7
    jr $ra

    .globl la128_sum_words32
la128_sum_words32:
    vreplgr2vr.w $vr16, $zero
1:  addi.d $t8, $zero, 4
    bltu $a1, $t8, 2f
    vld $vr0, $a0, 0
    vadd.w $vr16, $vr16, $vr0
    addi.d $a0, $a0, 16
    addi.d $a1, $a1, -4
    b 1b
2:  vpickve2gr.w $t0, $vr16, 0
    vpickve2gr.w $t1, $vr16, 1
    vpickve2gr.w $t2, $vr16, 2
    vpickve2gr.w $t3, $vr16, 3
    add.w $a0, $t0, $t1
    add.w $a0, $a0, $t2
    add.w $a0, $a0, $t3
    jr $ra

/* dst += src and dst -= src over byte elements, whole blocks only. */
    .globl la256_add_bytes
la256_add_bytes:
1:  addi.d $t8, $zero, 32
    bltu $a2, $t8, 2f
    xvld $xr0, $a0, 0
    xvld $xr1, $a1, 0
    xvadd.b $xr0, $xr0, $xr1
    xvst $xr0, $a0, 0
    addi.d $a0, $a0, 32
    addi.d $a1, $a1, 32
    addi.d $a2, $a2, -32
    b 1b
2:  jr $ra

    .globl la256_sub_bytes
la256_sub_bytes:
1:  addi.d $t8, $zero, 32
    bltu $a2, $t8, 2f
    xvld $xr0, $a0, 0
    xvld $xr1, $a1, 0
    xvsub.b $xr0, $xr0, $xr1
    xvst $xr0, $a0, 0
    addi.d $a0, $a0, 32
    addi.d $a1, $a1, 32
    addi.d $a2, $a2, -32
    b 1b
2:  jr $ra

    .globl la128_add_bytes
la128_add_bytes:
1:  addi.d $t8, $zero, 16
    bltu $a2, $t8, 2f
    vld $vr0, $a0, 0
    vld $vr1, $a1, 0
    vadd.b $vr0, $vr0, $vr1
    vst $vr0, $a0, 0
    addi.d $a0, $a0, 16
    addi.d $a1, $a1, 16
    addi.d $a2, $a2, -16
    b 1b
2:  jr $ra

    .globl la128_sub_bytes
la128_sub_bytes:
1:  addi.d $t8, $zero, 16
    bltu $a2, $t8, 2f
    vld $vr0, $a0, 0
    vld $vr1, $a1, 0
    vsub.b $vr0, $vr0, $vr1
    vst $vr0, $a0, 0
    addi.d $a0, $a0, 16
    addi.d $a1, $a1, 16
    addi.d $a2, $a2, -16
    b 1b
2:  jr $ra

/* Adler-32 block update, 32 bytes per iteration. a0=src, a1=bytes,
 * a2=a, a3=b, a4=32-byte weight table (32..1), a5=out[2]. */
    .globl la256_adler32
la256_adler32:
    xvreplgr2vr.b $xr24, $zero
    xvreplgr2vr.w $xr16, $zero
    xvreplgr2vr.w $xr18, $zero
    beqz $a1, 7f
1:  addi.d $t8, $zero, 32
    bltu $a1, $t8, 7f
    xvld $xr0, $a0, 0
    xvld $xr4, $a4, 0
    xvilvl.b $xr2, $xr24, $xr0
    xvilvh.b $xr3, $xr24, $xr0
    xvilvl.b $xr5, $xr24, $xr4
    xvilvh.b $xr6, $xr24, $xr4
    xvmul.h $xr7, $xr2, $xr5
    xvmul.h $xr8, $xr3, $xr6
    xvilvl.h $xr9, $xr24, $xr7
    xvilvh.h $xr10, $xr24, $xr7
    xvilvl.h $xr11, $xr24, $xr8
    xvilvh.h $xr12, $xr24, $xr8
    xvadd.w $xr16, $xr16, $xr9
    xvadd.w $xr16, $xr16, $xr10
    xvadd.w $xr16, $xr16, $xr11
    xvadd.w $xr16, $xr16, $xr12
    xvilvl.h $xr13, $xr24, $xr2
    xvilvh.h $xr14, $xr24, $xr2
    xvilvl.h $xr15, $xr24, $xr3
    xvilvh.h $xr17, $xr24, $xr3
    xvadd.w $xr18, $xr18, $xr13
    xvadd.w $xr18, $xr18, $xr14
    xvadd.w $xr18, $xr18, $xr15
    xvadd.w $xr18, $xr18, $xr17
    xvpickve2gr.w $t0, $xr16, 0
    xvpickve2gr.w $t1, $xr16, 1
    xvpickve2gr.w $t2, $xr16, 2
    xvpickve2gr.w $t3, $xr16, 3
    xvpickve2gr.w $t4, $xr16, 4
    xvpickve2gr.w $t5, $xr16, 5
    xvpickve2gr.w $t6, $xr16, 6
    xvpickve2gr.w $t7, $xr16, 7
    add.w $t0, $t0, $t1
    add.w $t0, $t0, $t2
    add.w $t0, $t0, $t3
    add.w $t0, $t0, $t4
    add.w $t0, $t0, $t5
    add.w $t0, $t0, $t6
    add.w $t0, $t0, $t7
    xvpickve2gr.w $t1, $xr18, 0
    xvpickve2gr.w $t2, $xr18, 1
    xvpickve2gr.w $t3, $xr18, 2
    xvpickve2gr.w $t4, $xr18, 3
    xvpickve2gr.w $t5, $xr18, 4
    xvpickve2gr.w $t6, $xr18, 5
    xvpickve2gr.w $t7, $xr18, 6
    xvpickve2gr.w $t8, $xr18, 7
    add.w $t1, $t1, $t2
    add.w $t1, $t1, $t3
    add.w $t1, $t1, $t4
    add.w $t1, $t1, $t5
    add.w $t1, $t1, $t6
    add.w $t1, $t1, $t7
    add.w $t1, $t1, $t8
    slli.d $t8, $a2, 5
    add.d $t8, $t8, $t0
    add.d $a3, $a3, $t8
    add.d $a2, $a2, $t1
    xvreplgr2vr.w $xr16, $zero
    xvreplgr2vr.w $xr18, $zero
    addi.d $a0, $a0, 32
    addi.d $a1, $a1, -32
    b 1b
7:  st.w $a2, $a5, 0
    st.w $a3, $a5, 4
    jr $ra

    .globl la128_adler32
la128_adler32:
    vreplgr2vr.b $vr24, $zero
    vreplgr2vr.w $vr16, $zero
    vreplgr2vr.w $vr18, $zero
    beqz $a1, 7f
1:  addi.d $t8, $zero, 32
    bltu $a1, $t8, 7f
    vld $vr0, $a0, 0
    vld $vr1, $a0, 16
    vld $vr4, $a4, 0
    vld $vr5, $a4, 16
    vilvl.b $vr2, $vr24, $vr0
    vilvh.b $vr3, $vr24, $vr0
    vilvl.b $vr6, $vr24, $vr4
    vilvh.b $vr7, $vr24, $vr4
    vmul.h $vr8, $vr2, $vr6
    vmul.h $vr9, $vr3, $vr7
    vilvl.h $vr10, $vr24, $vr8
    vilvh.h $vr11, $vr24, $vr8
    vilvl.h $vr12, $vr24, $vr9
    vilvh.h $vr13, $vr24, $vr9
    vadd.w $vr16, $vr16, $vr10
    vadd.w $vr16, $vr16, $vr11
    vadd.w $vr16, $vr16, $vr12
    vadd.w $vr16, $vr16, $vr13
    vilvl.h $vr14, $vr24, $vr2
    vilvh.h $vr15, $vr24, $vr2
    vilvl.h $vr17, $vr24, $vr3
    vilvh.h $vr19, $vr24, $vr3
    vadd.w $vr18, $vr18, $vr14
    vadd.w $vr18, $vr18, $vr15
    vadd.w $vr18, $vr18, $vr17
    vadd.w $vr18, $vr18, $vr19
    vilvl.b $vr2, $vr24, $vr1
    vilvh.b $vr3, $vr24, $vr1
    vilvl.b $vr6, $vr24, $vr5
    vilvh.b $vr7, $vr24, $vr5
    vmul.h $vr8, $vr2, $vr6
    vmul.h $vr9, $vr3, $vr7
    vilvl.h $vr10, $vr24, $vr8
    vilvh.h $vr11, $vr24, $vr8
    vilvl.h $vr12, $vr24, $vr9
    vilvh.h $vr13, $vr24, $vr9
    vadd.w $vr16, $vr16, $vr10
    vadd.w $vr16, $vr16, $vr11
    vadd.w $vr16, $vr16, $vr12
    vadd.w $vr16, $vr16, $vr13
    vilvl.h $vr14, $vr24, $vr2
    vilvh.h $vr15, $vr24, $vr2
    vilvl.h $vr17, $vr24, $vr3
    vilvh.h $vr19, $vr24, $vr3
    vadd.w $vr18, $vr18, $vr14
    vadd.w $vr18, $vr18, $vr15
    vadd.w $vr18, $vr18, $vr17
    vadd.w $vr18, $vr18, $vr19
    vpickve2gr.w $t0, $vr16, 0
    vpickve2gr.w $t1, $vr16, 1
    vpickve2gr.w $t2, $vr16, 2
    vpickve2gr.w $t3, $vr16, 3
    add.w $t0, $t0, $t1
    add.w $t0, $t0, $t2
    add.w $t0, $t0, $t3
    vpickve2gr.w $t1, $vr18, 0
    vpickve2gr.w $t2, $vr18, 1
    vpickve2gr.w $t3, $vr18, 2
    vpickve2gr.w $t4, $vr18, 3
    add.w $t1, $t1, $t2
    add.w $t1, $t1, $t3
    add.w $t1, $t1, $t4
    slli.d $t8, $a2, 5
    add.d $t8, $t8, $t0
    add.d $a3, $a3, $t8
    add.d $a2, $a2, $t1
    vreplgr2vr.w $vr16, $zero
    vreplgr2vr.w $vr18, $zero
    addi.d $a0, $a0, 32
    addi.d $a1, $a1, -32
    b 1b
7:  st.w $a2, $a5, 0
    st.w $a3, $a5, 4
    jr $ra

/* GF(2^8) multiply-by-constant XORed into dst. a0=dst, a1=src,
 * a2=low nibble tables (32 bytes, replicated), a3=high tables,
 * a4=bytes (multiple of 32/16). */
    .globl la256_gf_mul_xor
la256_gf_mul_xor:
    beqz $a4, 9f
    xvld $xr16, $a2, 0
    xvld $xr17, $a3, 0
    addi.d $t8, $zero, 0x0f
    xvreplgr2vr.b $xr5, $t8
1:  addi.d $t8, $zero, 32
    bltu $a4, $t8, 9f
    xvld $xr0, $a1, 0
    xvand.v $xr1, $xr0, $xr5
    xvsrli.b $xr2, $xr0, 4
    xvshuf.b $xr3, $xr16, $xr16, $xr1
    xvshuf.b $xr4, $xr17, $xr17, $xr2
    xvxor.v $xr3, $xr3, $xr4
    xvld $xr6, $a0, 0
    xvxor.v $xr3, $xr3, $xr6
    xvst $xr3, $a0, 0
    addi.d $a0, $a0, 32
    addi.d $a1, $a1, 32
    addi.d $a4, $a4, -32
    b 1b
9:  jr $ra

    .globl la128_gf_mul_xor
la128_gf_mul_xor:
    beqz $a4, 9f
    vld $vr16, $a2, 0
    vld $vr17, $a3, 0
    addi.d $t8, $zero, 0x0f
    vreplgr2vr.b $vr5, $t8
1:  addi.d $t8, $zero, 16
    bltu $a4, $t8, 9f
    vld $vr0, $a1, 0
    vand.v $vr1, $vr0, $vr5
    vsrli.b $vr2, $vr0, 4
    vshuf.b $vr3, $vr16, $vr16, $vr1
    vshuf.b $vr4, $vr17, $vr17, $vr2
    vxor.v $vr3, $vr3, $vr4
    vld $vr6, $a0, 0
    vxor.v $vr3, $vr3, $vr6
    vst $vr3, $a0, 0
    addi.d $a0, $a0, 16
    addi.d $a1, $a1, 16
    addi.d $a4, $a4, -16
    b 1b
9:  jr $ra

/* Execution-coherence probes for the managed emitters; not used in
 * production. Each returns a0 + constant. */
    .globl la_probe_add7
la_probe_add7:
    addi.d $a0, $a0, 7
    jr $ra

    .globl la_probe_add11
la_probe_add11:
    addi.d $a0, $a0, 11
    jr $ra