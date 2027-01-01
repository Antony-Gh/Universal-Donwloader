#pragma once

#include <stddef.h>
#include <stdint.h>

#ifdef _WIN32
#  ifdef UD_NATIVE_EXPORTS
#    define UD_NATIVE_API __declspec(dllexport)
#  else
#    define UD_NATIVE_API __declspec(dllimport)
#  endif
#else
#  define UD_NATIVE_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

/** Returns the ABI version implemented by ud_native (currently 1). */
UD_NATIVE_API uint32_t ud_native_abi_version(void);

/**
 * Scans [data + start_offset, data + len) for the next complete JPEG frame
 * bounded by SOI (0xFF 0xD8) .. EOI (0xFF 0xD9).
 *
 * Returns:
 *   1  when a complete frame is found (*out_soi, *out_eoi exclusive).
 *   0  when SOI is found (*out_soi) without a closing EOI (*out_eoi = 0).
 *  -1  when no SOI exists (*out_soi = 0, *out_eoi = 0).
 */
UD_NATIVE_API int32_t ud_find_jpeg_bounds(
    const uint8_t* data,
    size_t len,
    size_t start_offset,
    size_t* out_soi,
    size_t* out_eoi);

/** Computes Slice-by-8 IEEE 802.3 CRC-32 starting from seed (typically 0). */
UD_NATIVE_API uint32_t ud_crc32(uint32_t seed, const uint8_t* data, size_t len);

/** Computes 64-bit FNV-1a digest over a byte buffer. */
UD_NATIVE_API uint64_t ud_fnv1a64(uint64_t seed, const uint8_t* data, size_t len);

/**
 * Case-insensitive ASCII substring search over arbitrary bytes without allocating strings.
 * needle_lower must already be lowercase ASCII. Returns 1 if found, 0 otherwise.
 */
UD_NATIVE_API int32_t ud_contains_ascii_ci(
    const uint8_t* haystack,
    size_t haystack_len,
    const char* needle_lower,
    size_t needle_len);

/**
 * Computes a fast O(sample_bytes) fingerprint of a media file of any size (>4GB safe)
 * by hashing head, middle, and tail windows + file size via FNV-1a-64.
 *
 * Returns 0 on success, -1 on invalid args / open error / read failure.
 */
UD_NATIVE_API int32_t ud_fast_file_fingerprint(
    const char* utf8_path,
    uint64_t sample_bytes,
    uint64_t* out_file_size,
    uint64_t* out_digest64);

#ifdef __cplusplus
}
#endif
