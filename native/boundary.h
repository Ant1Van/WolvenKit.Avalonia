#pragma once
#include <stddef.h>
#include <stdint.h>
#if defined(_WIN32)
#if defined(wkcodec_EXPORTS)
#define WK_API __declspec(dllexport)
#else
#define WK_API __declspec(dllimport)
#endif
#else
#define WK_API __attribute__((visibility("default")))
#endif
#ifdef __cplusplus
extern "C" {
#endif
WK_API int Kraken_Compress(uint8_t* source,size_t source_size,uint8_t* destination,int level);
WK_API int Kraken_Decompress(const uint8_t* source,int64_t source_size,uint8_t* destination,int64_t output_size);
WK_API int WK_ResourcesDecompress(const uint8_t* source,int64_t source_size,uint8_t* destination,int64_t output_size);
WK_API uint64_t WK_LiveAllocationBytes(void);
WK_API int WK_LastError(void);
#ifdef __cplusplus
}
#endif
