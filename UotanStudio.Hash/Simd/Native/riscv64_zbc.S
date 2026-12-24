    .text
    .globl rv_rk_crc32
rv_rk_crc32:
    slli a2, a2, 32
    srli a2, a2, 32
    li t4, 0x4d0aea3a
    li t5, 0x04C10DB7
    li t6, 0x104d111de
1:
    beqz a1, 2f
    ld t0, 0(a0)
    rev8 t0, t0
    srli t1, t0, 32
    xor t1, t1, a2
    clmul t1, t1, t4
    slli t2, t0, 32
    xor t1, t1, t2
    clmulh t2, t1, t6
    clmul t3, t2, t5
    xor a2, t1, t3
    slli a2, a2, 32
    srli a2, a2, 32
    addi a0, a0, 8
    addi a1, a1, -8
    bnez a1, 1b
2:
    addiw a0, a2, 0
    ret
