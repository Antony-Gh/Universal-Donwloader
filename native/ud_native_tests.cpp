#include "ud_native.h"

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <string>
#include <vector>

namespace fs = std::filesystem;

static int g_failures = 0;

#define EXPECT_TRUE(cond, msg)                                                     \
    do {                                                                           \
        if (!(cond)) {                                                             \
            std::cerr << "[FAIL] " << (msg) << " (" << __FILE__ << ":" << __LINE__ \
                      << ")\n";                                                    \
            ++g_failures;                                                          \
        }                                                                          \
    } while (0)

template <typename A, typename B>
static void expect_eq(const A& expected, const B& actual, const char* msg) {
    if (!(expected == static_cast<A>(actual))) {
        std::cerr << "[FAIL] " << msg << ": expected=" << expected << ", actual=" << actual << "\n";
        ++g_failures;
    }
}

int main() {
    expect_eq(1U, ud_native_abi_version(), "ABI version must be 1");

    // Slice-by-8 IEEE 802.3 CRC-32 standard vector + incremental chaining
    const char* vec = "123456789";
    uint32_t full_crc = ud_crc32(0U, reinterpret_cast<const uint8_t*>(vec), 9);
    expect_eq(0xCBF43926U, full_crc, "CRC-32 of '123456789'");

    uint32_t part1 = ud_crc32(0U, reinterpret_cast<const uint8_t*>(vec), 4);
    uint32_t part2 = ud_crc32(part1, reinterpret_cast<const uint8_t*>(vec + 4), 5);
    expect_eq(full_crc, part2, "Incremental CRC-32 seed chaining");
    expect_eq(123U, ud_crc32(123U, nullptr, 0), "Empty buffer preserves CRC seed");

    // FNV-1a-64 deterministic hashing & chaining
    uint64_t h1 = ud_fnv1a64(0ULL, reinterpret_cast<const uint8_t*>(vec), 9);
    uint64_t h_p1 = ud_fnv1a64(0ULL, reinterpret_cast<const uint8_t*>(vec), 4);
    uint64_t h_p2 = ud_fnv1a64(h_p1, reinterpret_cast<const uint8_t*>(vec + 4), 5);
    EXPECT_TRUE(h1 != 0ULL, "FNV-1a-64 produces non-zero hash");
    expect_eq(h1, h_p2, "FNV-1a-64 chaining matches full digest");

    // JPEG SOI/EOI memchr scanner
    const uint8_t mjpeg[] = {0x00, 0xFF, 0xD8, 0x41, 0x42, 0xFF, 0xD9, 0xFF, 0xD8, 0x99};
    size_t soi = 999, eoi = 999;
    expect_eq(1, ud_find_jpeg_bounds(mjpeg, sizeof(mjpeg), 0, &soi, &eoi), "Complete JPEG found");
    expect_eq(size_t{1}, soi, "Complete JPEG SOI offset");
    expect_eq(size_t{7}, eoi, "Complete JPEG EOI exclusive offset");

    expect_eq(0, ud_find_jpeg_bounds(mjpeg, sizeof(mjpeg), eoi, &soi, &eoi), "Trailing partial JPEG detected");
    expect_eq(size_t{7}, soi, "Partial JPEG SOI offset");
    expect_eq(size_t{0}, eoi, "Partial JPEG EOI is 0");

    const uint8_t no_jpeg[] = {0x01, 0x02, 0x03, 0x04, 0x05};
    expect_eq(-1, ud_find_jpeg_bounds(no_jpeg, sizeof(no_jpeg), 0, &soi, &eoi), "Missing SOI returns -1");
    expect_eq(-1, ud_find_jpeg_bounds(no_jpeg, 3, 0, &soi, &eoi), "Short <4 buffer returns -1");

    // Zero-alloc ASCII case-insensitive search
    const char* html = "<!DOCTYPE html><html><title>Just a Moment...</title></html>";
    expect_eq(1, ud_contains_ascii_ci(reinterpret_cast<const uint8_t*>(html), std::strlen(html), "just a moment...", 14), "ASCII CI match");
    expect_eq(0, ud_contains_ascii_ci(reinterpret_cast<const uint8_t*>(html), std::strlen(html), "cf-turnstile", 12), "ASCII CI miss");
    expect_eq(1, ud_contains_ascii_ci(reinterpret_cast<const uint8_t*>(html), std::strlen(html), "", 0), "Empty needle matches");

    // Fast file fingerprint with UTF-8 non-ASCII filename
    fs::path tmp_dir = fs::temp_directory_path();
    fs::path media_file = tmp_dir / fs::u8path("ud_cpp_test_\xd9\x81\xd9\x8a\xd8\xaf\xd9\x8a\xd9\x88.mp4");
    {
        std::ofstream out(media_file, std::ios::binary | std::ios::trunc);
        std::vector<uint8_t> data(150000, 0x5A);
        data[0] = 0x46;
        data[data.size() / 2] = 0x7B;
        data.back() = 0x9E;
        out.write(reinterpret_cast<const char*>(data.data()), static_cast<std::streamsize>(data.size()));
    }

    auto u8 = media_file.u8string();
    std::string utf8_path(reinterpret_cast<const char*>(u8.data()), u8.size());
    uint64_t fsize = 0, digest1 = 0, digest2 = 0;
    expect_eq(0, ud_fast_file_fingerprint(utf8_path.c_str(), 16384ULL, &fsize, &digest1), "Fast file fingerprint succeeds on UTF-8 path");
    expect_eq(uint64_t{150000}, fsize, "Fast file fingerprint reports exact byte size");

    {
        std::ofstream mod(media_file, std::ios::binary | std::ios::in | std::ios::out);
        mod.seekp(100);
        char flipped = 0x11;
        mod.write(&flipped, 1);
    }
    expect_eq(0, ud_fast_file_fingerprint(utf8_path.c_str(), 16384ULL, &fsize, &digest2), "Second fingerprint succeeds");
    EXPECT_TRUE(digest1 != digest2, "Header mutation changes fast fingerprint");

    std::error_code ec;
    fs::remove(media_file, ec);
    expect_eq(-1, ud_fast_file_fingerprint(utf8_path.c_str(), 16384ULL, &fsize, &digest2), "Removed file returns -1");

    if (g_failures == 0) {
        std::cout << "[PASS] ud_native_tests: all C++17 assertions passed.\n";
        return 0;
    }
    return 1;
}
