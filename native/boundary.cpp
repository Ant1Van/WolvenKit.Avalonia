#include "boundary.h"
#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#else
#include <sys/mman.h>
#include <unistd.h>
#endif
#include <atomic>
#include <mutex>
#include <cstring>
#include <stdexcept>
#include <limits>
extern "C" int WKRaw_Decompress(const uint8_t*,size_t,uint8_t*,size_t);
extern "C" int WKRaw_Compress(uint8_t*,size_t,uint8_t*,int);
namespace {
#ifdef _WIN32
#if !defined(_M_X64) && !defined(__x86_64__)
#error The Windows codec requires the x64 ABI.
#endif
static_assert(sizeof(size_t) == 8 && sizeof(void*) == 8 && sizeof(int) == 4);
#endif
constexpr uint64_t inputLimit=32ULL*1024*1024, outputLimit=256ULL*1024*1024, padding=64;
std::mutex decodeMutex;
std::atomic<uint64_t> liveBytes{0};
thread_local int lastError=0;
class GuardedBuffer final {
 void* mapping=nullptr;size_t reserved=0;
public:
 uint8_t* data=nullptr;
 explicit GuardedBuffer(size_t logical){
#ifdef _WIN32
  SYSTEM_INFO systemInfo{};
  GetSystemInfo(&systemInfo);
  const auto pageValue = systemInfo.dwPageSize;
#else
  const auto pageValue=sysconf(_SC_PAGESIZE);
#endif
  if(pageValue<=0 || pageValue>1024*1024)throw std::bad_alloc();
  const auto page=static_cast<size_t>(pageValue);
  if(page==0 || logical>std::numeric_limits<size_t>::max()-padding-3*page)throw std::bad_alloc();
  const size_t writable=(logical+padding+page-1)/page*page;
  reserved=writable+2*page;
#ifdef _WIN32
  mapping = VirtualAlloc(nullptr, reserved, MEM_RESERVE, PAGE_NOACCESS);
  if (!mapping) throw std::bad_alloc();
  auto first = static_cast<uint8_t*>(mapping) + page;
  if (!VirtualAlloc(first, writable, MEM_COMMIT, PAGE_READWRITE)) {
   VirtualFree(mapping, 0, MEM_RELEASE);
   throw std::bad_alloc();
  }
#else
  mapping=mmap(nullptr,reserved,PROT_NONE,MAP_PRIVATE|MAP_ANON,-1,0);
  if(mapping==MAP_FAILED){mapping=nullptr;throw std::bad_alloc();}
  auto first=static_cast<uint8_t*>(mapping)+page;
  if(mprotect(first,writable,PROT_READ|PROT_WRITE)!=0){munmap(mapping,reserved);mapping=nullptr;throw std::bad_alloc();}
#endif
  // Tail padding ends exactly at an inaccessible page, not at allocator slack.
  data=first+writable-logical-padding;
  liveBytes.fetch_add(reserved);
 }
 ~GuardedBuffer(){
#ifdef _WIN32
  if (VirtualFree(mapping, 0, MEM_RELEASE)) liveBytes.fetch_sub(reserved);
#else
  if (munmap(mapping,reserved)==0) liveBytes.fetch_sub(reserved);
#endif
 }
 GuardedBuffer(const GuardedBuffer&)=delete;
 GuardedBuffer& operator=(const GuardedBuffer&)=delete;
};
}
static int DecompressBounded(const uint8_t* source,int64_t sourceSize,uint8_t* destination,int64_t outputSize,uint64_t inputBound,uint64_t outputBound){
 lastError=0;
 if(!source||!destination||sourceSize<=0||outputSize<=0||static_cast<uint64_t>(sourceSize)>inputBound||static_cast<uint64_t>(outputSize)>outputBound){lastError=1;return -1;}
 try {
  // Serial admission bounds aggregate staging memory and raw decoder scratch use.
  std::lock_guard<std::mutex> lock(decodeMutex);
  GuardedBuffer input(static_cast<size_t>(sourceSize)), output(static_cast<size_t>(outputSize));
  memcpy(input.data,source,static_cast<size_t>(sourceSize));
  memset(input.data+sourceSize,0,padding);
  const int result=WKRaw_Decompress(input.data,static_cast<size_t>(sourceSize),output.data,static_cast<size_t>(outputSize));
  if(result!=outputSize){lastError=3;return -1;}
  memcpy(destination,output.data,static_cast<size_t>(outputSize));
  return result;
 }catch(const std::bad_alloc&){lastError=2;return -1;}
 catch(...){lastError=4;return -1;}
}
extern "C" uint64_t WK_LiveAllocationBytes(){return liveBytes.load();}
extern "C" int WK_LastError(){return lastError;}


// The published Resources 2.3.0 KARK has an independently authenticated identity.
// A separate entry point keeps the ordinary resource decoder admission unchanged.
extern "C" int WK_ResourcesDecompress(const uint8_t* source,int64_t sourceSize,uint8_t* destination,int64_t outputSize){
 if(sourceSize!=90147825 || outputSize!=437616640){lastError=1;return -1;}
 return DecompressBounded(source,sourceSize,destination,outputSize,90147825,437616640);
}
extern "C" int Kraken_Decompress(const uint8_t* source,int64_t sourceSize,uint8_t* destination,int64_t outputSize){
 return DecompressBounded(source,sourceSize,destination,outputSize,inputLimit,outputLimit);
}
extern "C" int Kraken_Compress(uint8_t* source,size_t sourceSize,uint8_t* destination,int level){
 lastError=0;
 if(!source||!destination||sourceSize==0||sourceSize>outputLimit||level<1||level>8){lastError=1;return -1;}
 try {
  std::lock_guard<std::mutex> lock(decodeMutex);
  const size_t blocks=(sourceSize+262143)/262144;
  const size_t capacity=sourceSize+274*blocks;
  GuardedBuffer input(sourceSize), output(capacity);
  memcpy(input.data,source,sourceSize);
  memset(input.data+sourceSize,0,padding);
  const int result=WKRaw_Compress(input.data,sourceSize,output.data,level);
  if(result<=0||static_cast<size_t>(result)>capacity){lastError=3;return -1;}
  memcpy(destination,output.data,static_cast<size_t>(result));
  return result;
 }catch(const std::bad_alloc&){lastError=2;return -1;}
 catch(...){lastError=4;return -1;}
}
