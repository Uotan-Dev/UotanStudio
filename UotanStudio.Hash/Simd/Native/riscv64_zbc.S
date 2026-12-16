/*
 * RISC-V 64 Zbc kernel for UotanStudio.Hash.RockchipCrc32.
 *
 * The Rockchip polynomial is MSB-first, x^32 + 0x04C10DB7, with no final XOR, so the 8-byte state update is
 *   state' = (state * x^64 + word * x^32) mod P.
 * clmul computes state * K and high * K with K = x^64 mod P; the low 32 bits enter as low << 32. A GF(2) Barrett
 * reduction with MU = floor(x^64 / P) turns the 64-bit intermediate back into a 32-bit register in two carry-less
 * multiplies. Every constant is derived from the polynomial and checked by the managed activation self-test.
 *
 * uint32_t rv_rk_crc32(const uint8_t *data, size_t len, uint32_t seed)
 *   len must be a multiple of 8 and data must be 8-byte aligned; the managed caller peels the head. Scalar values
 *   narrower than XLEN are sign-extended by the RISC-V ABI, so the entry truncates the seed and the exit sign-extends
 *   the result. The kernel is a leaf function with no literal pools or absolute addresses, so its .text is position
 *   independent.
 *
 * Assembled on the target with: as -march=rv64gc_zbc_zbb riscv64_zbc.S -o riscv64_zbc.o
 */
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
