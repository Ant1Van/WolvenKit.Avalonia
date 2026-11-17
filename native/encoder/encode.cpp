#include "encode.h"
#include <cstring>
#include <memory>
#include <new>

extern "C" int Kraken_Compress(uint8_t*, size_t, uint8_t*, int);

namespace {
#ifdef WK_ENCODE_TEST_STAGING_FAILURE
uint8_t* allocate(size_t) { throw std::bad_alloc(); }
#else
uint8_t* allocate(size_t size) { return new uint8_t[size]; }
#endif
}

extern "C" EncodeStatus WK_EncodeV1(const uint8_t* input, size_t size, int32_t level,
                                    uint8_t* output, size_t capacity, size_t* written) noexcept {
    if (!written) return EncodeStatus::InvalidInput;
    *written = 0;
    if (!input || !output || size == 0 || size > MaxResearchInput || level < 1 || level > 7)
        return EncodeStatus::InvalidInput;
    if (capacity == 0) return EncodeStatus::InsufficientCapacity;

    const size_t stagingCapacity = EncodeCapacity(size);
    try {
        const std::unique_ptr<uint8_t[]> source(allocate(size));
        const std::unique_ptr<uint8_t[]> staging(allocate(stagingCapacity));
        std::memcpy(source.get(), input, size);
        const int result = Kraken_Compress(source.get(), size, staging.get(), level);
        if (result < 0) return EncodeStatus::EncoderFailure;
        if (result == 0 || static_cast<size_t>(result) > stagingCapacity)
            return EncodeStatus::InvalidResult;
        const auto produced = static_cast<size_t>(result);
        if (produced > capacity) return EncodeStatus::InsufficientCapacity;

        std::memcpy(output, staging.get(), produced);
        *written = produced;
        return EncodeStatus::Ok;
    } catch (const std::bad_alloc&) {
        return EncodeStatus::AllocationFailure;
    } catch (...) {
        return EncodeStatus::EncoderFailure;
    }
}
