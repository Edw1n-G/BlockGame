# Immutable indexed-mesh golden fixtures

Captured before the packed-face implementation from engine revision
`e8a33676a9ea48ebf264b62c46c37ea8692c45cb`; committed with the original-format
assertion in `3f74384ca9134c4618b71aae6525d3cf6b72eba3`.

`PackedFaceGoldenTests` constructs seeded synthetic 27-chunk neighborhoods (seeds
1 and 42), with the center at (-2, 3, -1), for LOD 0, 1 and 2. Each block is stone
with probability 1/4 using the seeded .NET Random sequence. Neighbors are populated
to exercise border culling and AO. These are geometry fixtures, not generated-world
terrain snapshots. Existing frozen-terrain benchmark checks cover generated terrain.

Binary layout: little-endian int32 vertex byte count, original 16-byte vertex
records, little-endian int32 index count, original uint32 triangle indices.
The candidate decoder must reproduce every byte, including corner order, layers,
AO, zero padding and triangle order. Do not regenerate these fixtures to accept a
new geometry result. The production renderer does not use this expanded format.

| File | Faces | Indices | SHA-256 |
|---|---:|---:|---|
| mesh-1-lod0.bin | 4644 | 27864 | `780a34750da325ca74190295c90454d4af4079601ccf42fdb90c0abb256d98c4` |
| mesh-1-lod1.bin | 4644 | 27864 | `1a0e3328b75b24dba62c4251877f927338496fb368ac737ee7364b8356438160` |
| mesh-1-lod2.bin | 4644 | 27864 | `1a0e3328b75b24dba62c4251877f927338496fb368ac737ee7364b8356438160` |
| mesh-42-lod0.bin | 4674 | 28044 | `fc5f31388a1275a94094cd183a467bdcfbba1b65da61abeeefa35389cfd0460f` |
| mesh-42-lod1.bin | 4674 | 28044 | `2741de00ac3a58b18077bff9c99c15cef946bfd194f5d08fc07c0d0680305505` |
| mesh-42-lod2.bin | 4674 | 28044 | `2741de00ac3a58b18077bff9c99c15cef946bfd194f5d08fc07c0d0680305505` |
