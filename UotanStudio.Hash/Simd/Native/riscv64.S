
    .text
    .option arch, +v

    .globl rv_xor
rv_xor:
1:  vsetvli t0, a2, e8, m8, ta, ma
    vle8.v v0, (a0)
    vle8.v v8, (a1)
    vxor.vv v0, v0, v8
    vse8.v v0, (a0)
    add a0, a0, t0
    add a1, a1, t0
    sub a2, a2, t0
    bnez a2, 1b
    ret

    .globl rv_xor_const
rv_xor_const:
    vsetvli t4, zero, e8, m8, ta, ma
    vmv.v.x v24, a1
1:  vsetvli t0, a2, e8, m8, ta, ma
    vle8.v v0, (a0)
    vxor.vv v0, v0, v24
    vse8.v v0, (a0)
    add a0, a0, t0
    sub a2, a2, t0
    bnez a2, 1b
    ret

    .globl rv_sum
rv_sum:
    vsetvli t4, zero, e32, m8, ta, ma
    vmv.v.i v16, 0
1:  vsetvli t0, a1, e8, m2, ta, ma
    vle8.v v0, (a0)
    vmv.v.i v4, 0
    vwaddu.vv v8, v0, v4
    vsetvli t4, t0, e16, m4, ta, ma
    vmv.v.i v12, 0
    vwaddu.vv v24, v8, v12
    vsetvli t4, t0, e32, m8, tu, ma
    vadd.vv v16, v16, v24
    add a0, a0, t0
    sub a1, a1, t0
    bnez a1, 1b
    vsetvli t4, zero, e32, m8, ta, ma
    vmv.v.i v24, 0
    vredsum.vs v0, v16, v24
    vmv.x.s a0, v0
    ret

    .globl rv_xor_fold
rv_xor_fold:
    vsetvli t4, zero, e16, m8, ta, ma
    vmv.v.i v16, 0
1:  vsetvli t0, a1, e16, m8, tu, ma
    vle16.v v0, (a0)
    vxor.vv v16, v16, v0
    slli t3, t0, 1
    add a0, a0, t3
    sub a1, a1, t0
    bnez a1, 1b
    vsetvli t4, zero, e16, m1, ta, ma
    vmv.v.i v24, 0
    vsetvli t4, zero, e16, m8, ta, ma
    vredxor.vs v0, v16, v24
    vmv.x.s a0, v0
    slli a0, a0, 48
    srli a0, a0, 48
    ret

    .globl rv_sum_words32
rv_sum_words32:
    vsetvli t4, zero, e32, m1, ta, ma
    vmv.v.i v8, 0
1:  vsetvli t0, a1, e32, m1, tu, ma
    vle32.v v0, (a0)
    vadd.vv v8, v8, v0
    slli t3, t0, 2
    add a0, a0, t3
    sub a1, a1, t0
    bnez a1, 1b
    vsetvli t4, zero, e32, m1, ta, ma
    vmv.v.i v16, 0
    vredsum.vs v0, v8, v16
    vmv.x.s a0, v0
    ret

    .globl rv_add_bytes
rv_add_bytes:
1:  vsetvli t0, a2, e8, m8, ta, ma
    vle8.v v0, (a0)
    vle8.v v8, (a1)
    vadd.vv v0, v0, v8
    vse8.v v0, (a0)
    add a0, a0, t0
    add a1, a1, t0
    sub a2, a2, t0
    bnez a2, 1b
    ret

    .globl rv_sub_bytes
rv_sub_bytes:
1:  vsetvli t0, a2, e8, m8, ta, ma
    vle8.v v0, (a0)
    vle8.v v8, (a1)
    vsub.vv v0, v0, v8
    vse8.v v0, (a0)
    add a0, a0, t0
    add a1, a1, t0
    sub a2, a2, t0
    bnez a2, 1b
    ret

    .globl rv_adler32
rv_adler32:
    vsetvli t4, zero, e16, m4, ta, ma
    vmv.v.i v12, 0
    beqz a1, 9f
    li t5, 32
1:  vsetvli t0, t5, e8, m2, ta, ma
    vle8.v v0, (a0)
    vwaddu.vx v4, v0, x0
    vsetvli t4, t5, e16, m4, ta, ma
    vmv.v.i v8, 0
    li t6, 1
    vwredsum.vs v16, v4, v12
    vsetvli t4, zero, e32, m1, ta, ma
    vmv.x.s t1, v16
    vsetvli t4, t5, e16, m4, ta, ma
    vslideup.vx v8, v4, t6
    vadd.vv v4, v4, v8
    slli t6, t6, 1
    vmv.v.i v8, 0
    vslideup.vx v8, v4, t6
    vadd.vv v4, v4, v8
    slli t6, t6, 1
    vmv.v.i v8, 0
    vslideup.vx v8, v4, t6
    vadd.vv v4, v4, v8
    slli t6, t6, 1
    vmv.v.i v8, 0
    vslideup.vx v8, v4, t6
    vadd.vv v4, v4, v8
    slli t6, t6, 1
    vmv.v.i v8, 0
    vslideup.vx v8, v4, t6
    vadd.vv v4, v4, v8
    vwredsum.vs v16, v4, v12
    vsetvli t4, zero, e32, m1, ta, ma
    vmv.x.s t2, v16
    slli t3, a2, 5
    add t3, t3, t2
    add a3, a3, t3
    add a2, a2, t1
    addi a0, a0, 32
    addi a1, a1, -32
    bnez a1, 1b
9:  sw a2, 0(a4)
    sw a3, 4(a4)
    ret

    .globl rv_gf_mul_xor
rv_gf_mul_xor:
    beqz a4, 9f
    li t5, 16
    vsetvli t4, t5, e8, m1, ta, ma
    vle8.v v16, (a2)
    vle8.v v17, (a3)
    li t6, 0x0f
1:  vsetvli t0, a4, e8, m1, ta, ma
    vle8.v v0, (a1)
    vand.vx v1, v0, t6
    vsrl.vi v2, v0, 4
    vrgather.vv v3, v16, v1
    vrgather.vv v4, v17, v2
    vxor.vv v3, v3, v4
    vle8.v v8, (a0)
    vxor.vv v3, v3, v8
    vse8.v v3, (a0)
    add a0, a0, t0
    add a1, a1, t0
    sub a4, a4, t0
    bnez a4, 1b
9:  ret

    .globl rv_probe_add7
rv_probe_add7:
    addi a0, a0, 7
    ret

    .globl rv_probe_add11
rv_probe_add11:
    addi a0, a0, 11
    ret