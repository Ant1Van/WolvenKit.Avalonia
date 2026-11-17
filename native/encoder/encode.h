#pragma once

#include <cstddef>
#include <cstdint>

enum class EncodeStatus : int32_t {
    Ok = 0,
    InvalidInput = 1,
    InsufficientCapacity = 2,
    AllocationFailure = 3,
    EncoderFailure = 4,
    InvalidResult = 5,
};

constexpr size_t MaxResearchInput = 4 * 1024 * 1024;
constexpr size_t EncodeCapacity(size_t size) {
    return size + 274 * ((size + 0x3ffff) / 0x40000);
}

// Caller supplies valid, mutually disjoint memory spans and a separate length field.
extern "C" EncodeStatus WK_EncodeV1(const uint8_t* input, size_t size, int32_t level,
                                    uint8_t* output, size_t capacity, size_t* written) noexcept;
