#ifndef UOTAN_VA_H
#define UOTAN_VA_H

#include <stdint.h>

#define UV_API __attribute__((visibility("default")))
#define UV_ABI_VERSION 2
#define UV_ERROR_BYTES 1024

typedef struct uv_decoder uv_decoder;
typedef struct uv_frame_info {
    int32_t width, height, stride, length;
    int32_t matrix, range;
    int64_t pts;
} uv_frame_info;

typedef struct uv_dmabuf_object {
    int32_t fd;
    uint32_t size;
    uint64_t modifier;
} uv_dmabuf_object;
typedef struct uv_dmabuf_layer {
    uint32_t format, planes;
    uint32_t object_index[4], offset[4], pitch[4];
} uv_dmabuf_layer;
typedef struct uv_dmabuf_frame {
    uint32_t fourcc, width, height;
    uint32_t object_count;
    uv_dmabuf_object objects[4];
    uint32_t layer_count;
    uv_dmabuf_layer layers[4];
    int32_t matrix, range;
    int64_t pts;
} uv_dmabuf_frame;

UV_API int uv_abi_version(void);
UV_API int uv_open(int codec, const char *node, uv_decoder **result, char *error);
UV_API void uv_close(uv_decoder *decoder);
UV_API int uv_send(uv_decoder *decoder, const uint8_t *data, int length, int64_t pts, char *error);
UV_API int uv_receive(uv_decoder *decoder, uv_frame_info *info, char *error);
UV_API int uv_copy(uv_decoder *decoder, uint8_t *destination, int capacity, char *error);
UV_API int uv_export(uv_decoder *decoder, uv_dmabuf_frame *frame, char *error);
UV_API void uv_release_frame(uv_decoder *decoder);
UV_API void uv_reset(uv_decoder *decoder);

#endif
