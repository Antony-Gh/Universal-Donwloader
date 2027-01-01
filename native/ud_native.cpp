#ifndef UD_NATIVE_EXPORTS
#  define UD_NATIVE_EXPORTS
#endif
#include "ud_native.h"

#include <algorithm>
#include <array>
#include <cstdio>
#include <cstring>
#include <vector>

#ifdef _WIN32
#  ifndef WIN32_LEAN_AND_MEAN
#    define WIN32_LEAN_AND_MEAN
#  endif
#  include <windows.h>
#endif

namespace {

constexpr uint64_t kFnvOffsetBasis64 = 14695981039346656037ULL;
constexpr uint64_t kFnvPrime64 = 1099511628211ULL;

struct Crc32Slice8Tables {
    uint32_t tables[8][256]{};

    Crc32Slice8Tables() {
        for (uint32_t i = 0; i < 256; ++i) {
            uint32_t c = i;
            for (int k = 0; k < 8; ++k) {
                c = (c & 1U) ? (0xEDB88320U ^ (c >> 1)) : (c >> 1);
            }
            tables[0][i] = c;
        }
        for (size_t t = 1; t < 8; ++t) {
            for (uint32_t i = 0; i < 256; ++i) {
                uint32_t prev = tables[t - 1][i];
                tables[t][i] = (prev >> 8) ^ tables[0][prev & 0xFFU];
            }
        }
    }
};

const Crc32Slice8Tables& crc_tables() {
    static const Crc32Slice8Tables instance;
    return instance;
}

inline uint8_t to_ascii_lower(uint8_t ch) {
    return (ch >= static_cast<uint8_t>('A') && ch <= static_cast<uint8_t>('Z'))
        ? static_cast<uint8_t>(ch + 32)
        : ch;
}

const uint8_t* find_two_byte_marker(const uint8_t* data, size_t start, size_t end_exclusive, uint8_t b0, uint8_t b1) {
    if (start + 1 >= end_exclusive) {
        return nullptr;
    }
    const size_t scan_limit = end_exclusive - 1;
    size_t pos = start;
    while (pos < scan_limit) {
        const void* hit = std::memchr(data + pos, b0, scan_limit - pos);
        if (!hit) {
            return nullptr;
        }
        const auto* p = static_cast<const uint8_t*>(hit);
        if (p[1] == b1) {
            return p;
        }
        pos = static_cast<size_t>(p - data) + 1;
    }
    return nullptr;
}

inline uint64_t fnv1a_update(uint64_t hash, const uint8_t* data, size_t len) {
    for (size_t i = 0; i < len; ++i) {
        hash ^= static_cast<uint64_t>(data[i]);
        hash *= kFnvPrime64;
    }
    return hash;
}

inline bool seek_and_tell_64(std::FILE* fp, int64_t offset, int origin, uint64_t* out_pos = nullptr) {
#ifdef _WIN32
    if (_fseeki64(fp, offset, origin) != 0) {
        return false;
    }
    if (out_pos) {
        __int64 pos = _ftelli64(fp);
        if (pos < 0) {
            return false;
        }
        *out_pos = static_cast<uint64_t>(pos);
    }
    return true;
#else
    if (fseeko(fp, static_cast<off_t>(offset), origin) != 0) {
        return false;
    }
    if (out_pos) {
        off_t pos = ftello(fp);
        if (pos < 0) {
            return false;
        }
        *out_pos = static_cast<uint64_t>(pos);
    }
    return true;
#endif
}

std::FILE* open_utf8_readonly(const char* utf8_path) {
    if (!utf8_path || !*utf8_path) {
        return nullptr;
    }
#ifdef _WIN32
    int needed = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, utf8_path, -1, nullptr, 0);
    if (needed <= 0) {
        return nullptr;
    }
    std::vector<wchar_t> wide(static_cast<size_t>(needed));
    if (MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, utf8_path, -1, wide.data(), needed) <= 0) {
        return nullptr;
    }
    return _wfopen(wide.data(), L"rb");
#else
    return std::fopen(utf8_path, "rb");
#endif
}

}  // namespace

extern "C" {

UD_NATIVE_API uint32_t ud_native_abi_version(void) {
    return 1U;
}

UD_NATIVE_API int32_t ud_find_jpeg_bounds(
    const uint8_t* data,
    size_t len,
    size_t start_offset,
    size_t* out_soi,
    size_t* out_eoi) {
    if (out_soi) *out_soi = 0;
    if (out_eoi) *out_eoi = 0;
    if (!data || len < 4 || start_offset + 1 >= len) {
        return -1;
    }

    const uint8_t* soi_ptr = find_two_byte_marker(data, start_offset, len, 0xFFU, 0xD8U);
    if (!soi_ptr) {
        return -1;
    }

    const size_t soi = static_cast<size_t>(soi_ptr - data);
    if (out_soi) {
        *out_soi = soi;
    }

    const uint8_t* eoi_ptr = find_two_byte_marker(data, soi + 2, len, 0xFFU, 0xD9U);
    if (!eoi_ptr) {
        return 0;
    }

    if (out_eoi) {
        *out_eoi = static_cast<size_t>(eoi_ptr - data) + 2;
    }
    return 1;
}

UD_NATIVE_API uint32_t ud_crc32(uint32_t seed, const uint8_t* data, size_t len) {
    if (!data || len == 0) {
        return seed;
    }
    const auto& tbl = crc_tables().tables;
    uint32_t crc = ~seed;
    size_t i = 0;

    while (i + 8 <= len) {
        uint32_t lo =
            static_cast<uint32_t>(data[i]) |
            (static_cast<uint32_t>(data[i + 1]) << 8) |
            (static_cast<uint32_t>(data[i + 2]) << 16) |
            (static_cast<uint32_t>(data[i + 3]) << 24);
        uint32_t hi =
            static_cast<uint32_t>(data[i + 4]) |
            (static_cast<uint32_t>(data[i + 5]) << 8) |
            (static_cast<uint32_t>(data[i + 6]) << 16) |
            (static_cast<uint32_t>(data[i + 7]) << 24);

        lo ^= crc;
        crc =
            tbl[7][lo & 0xFFU] ^
            tbl[6][(lo >> 8) & 0xFFU] ^
            tbl[5][(lo >> 16) & 0xFFU] ^
            tbl[4][(lo >> 24) & 0xFFU] ^
            tbl[3][hi & 0xFFU] ^
            tbl[2][(hi >> 8) & 0xFFU] ^
            tbl[1][(hi >> 16) & 0xFFU] ^
            tbl[0][(hi >> 24) & 0xFFU];
        i += 8;
    }

    while (i < len) {
        crc = (crc >> 8) ^ tbl[0][(crc ^ data[i]) & 0xFFU];
        ++i;
    }

    return ~crc;
}

UD_NATIVE_API uint64_t ud_fnv1a64(uint64_t seed, const uint8_t* data, size_t len) {
    uint64_t h = (seed == 0ULL) ? kFnvOffsetBasis64 : seed;
    if (!data || len == 0) {
        return h;
    }
    return fnv1a_update(h, data, len);
}

UD_NATIVE_API int32_t ud_contains_ascii_ci(
    const uint8_t* haystack,
    size_t haystack_len,
    const char* needle_lower,
    size_t needle_len) {
    if (!needle_lower || needle_len == 0) {
        return 1;
    }
    if (!haystack || haystack_len < needle_len) {
        return 0;
    }

    const uint8_t first = static_cast<uint8_t>(needle_lower[0]);
    const size_t limit = haystack_len - needle_len + 1;
    for (size_t i = 0; i < limit; ++i) {
        if (to_ascii_lower(haystack[i]) != first) {
            continue;
        }
        bool match = true;
        for (size_t j = 1; j < needle_len; ++j) {
            if (to_ascii_lower(haystack[i + j]) != static_cast<uint8_t>(needle_lower[j])) {
                match = false;
                break;
            }
        }
        if (match) {
            return 1;
        }
    }
    return 0;
}

UD_NATIVE_API int32_t ud_fast_file_fingerprint(
    const char* utf8_path,
    uint64_t sample_bytes,
    uint64_t* out_file_size,
    uint64_t* out_digest64) {
    if (out_file_size) *out_file_size = 0ULL;
    if (out_digest64) *out_digest64 = 0ULL;

    std::FILE* fp = open_utf8_readonly(utf8_path);
    if (!fp) {
        return -1;
    }

    uint64_t file_size = 0ULL;
    if (!seek_and_tell_64(fp, 0, SEEK_END, &file_size)) {
        std::fclose(fp);
        return -1;
    }

    const uint64_t window = std::max<uint64_t>(4096ULL, std::min<uint64_t>(sample_bytes == 0 ? 65536ULL : sample_bytes, 1048576ULL));
    std::vector<uint8_t> buf(static_cast<size_t>(window));

    uint64_t hash = kFnvOffsetBasis64;
    uint8_t size_bytes[8]{};
    for (int b = 0; b < 8; ++b) {
        size_bytes[b] = static_cast<uint8_t>((file_size >> (b * 8)) & 0xFFULL);
    }
    hash = fnv1a_update(hash, size_bytes, sizeof(size_bytes));

    if (file_size > 0ULL) {
        std::array<uint64_t, 3> offsets{};
        size_t offset_count = 0;
        offsets[offset_count++] = 0ULL;

        if (file_size > window * 2ULL) {
            offsets[offset_count++] = (file_size - window) / 2ULL;
        }
        if (file_size > window) {
            offsets[offset_count++] = file_size - window;
        }

        for (size_t idx = 0; idx < offset_count; ++idx) {
            uint64_t off = offsets[idx];
            size_t to_read = static_cast<size_t>(std::min<uint64_t>(window, file_size - off));
            if (!seek_and_tell_64(fp, static_cast<int64_t>(off), SEEK_SET, nullptr)) {
                std::fclose(fp);
                return -1;
            }
            size_t got = std::fread(buf.data(), 1, to_read, fp);
            if (got != to_read && std::ferror(fp)) {
                std::fclose(fp);
                return -1;
            }
            hash = fnv1a_update(hash, buf.data(), got);
        }
    }

    std::fclose(fp);
    if (out_file_size) *out_file_size = file_size;
    if (out_digest64) *out_digest64 = hash;
    return 0;
}

}  // extern "C"
