#include "encode.h"
#include <array>
#include <cstdio>
#include <new>
#include <vector>

namespace {
constexpr uint8_t version = 1;

int reply(EncodeStatus status, const uint8_t* payload = nullptr, uint32_t size = 0) {
    const std::array<uint8_t, 6> header{version, static_cast<uint8_t>(status),
        static_cast<uint8_t>(size), static_cast<uint8_t>(size >> 8),
        static_cast<uint8_t>(size >> 16), static_cast<uint8_t>(size >> 24)};
    if (std::fwrite(header.data(), 1, header.size(), stdout) != header.size() ||
        (size && std::fwrite(payload, 1, size, stdout) != size) || std::fflush(stdout) != 0) {
        std::fputs("Could not write encoder response.\n", stderr);
        return 1;
    }
    return 0;
}

int run() {
    std::array<uint8_t, 6> header{};
    if (std::fread(header.data(), 1, header.size(), stdin) != header.size())
        return std::ferror(stdin) ? 1 : reply(EncodeStatus::InvalidInput);
    const auto length = uint32_t{header[2]} | uint32_t{header[3]} << 8 |
        uint32_t{header[4]} << 16 | uint32_t{header[5]} << 24;
    if (header[0] != version || header[1] < 1 || header[1] > 7 ||
        length == 0 || length > MaxResearchInput)
        return reply(EncodeStatus::InvalidInput);

    const size_t capacity = EncodeCapacity(length);
    std::vector<uint8_t> input(length);
    if (std::fread(input.data(), 1, length, stdin) != length)
        return std::ferror(stdin) ? 1 : reply(EncodeStatus::InvalidInput);
    if (std::fgetc(stdin) != EOF) return reply(EncodeStatus::InvalidInput);
    if (std::ferror(stdin)) return 1;

    std::vector<uint8_t> output(capacity);
    size_t written = 0;
    const auto status = WK_EncodeV1(input.data(), length, header[1], output.data(), capacity, &written);
    if (status != EncodeStatus::Ok) return reply(status);
    if (written == 0 || written > capacity) return reply(EncodeStatus::InvalidResult);
    return reply(status, output.data(), static_cast<uint32_t>(written));
}
}

int main() {
    try { return run(); }
    catch (const std::bad_alloc&) { return reply(EncodeStatus::AllocationFailure); }
}
