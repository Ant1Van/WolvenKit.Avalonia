#include "boundary.h"
#include <sys/mman.h>
#include <unistd.h>
#include <atomic>
#include <mutex>
#include <cstring>
#include <stdexcept>
#include <limits>
extern "C" int WKRaw_Decompress(const uint8_t*,size_t,uint8_t*,size_t);
namespace {
constexpr uint64_t inputLimit=32ULL*1024*1024, outputLimit=256ULL*1024*1024, padding=64;
std::mutex decodeMutex;
std::atomic<uint64_t> liveBytes{0};
thread_local int lastError=0;
class GuardedBuffer final {
 void* mapping=nullptr;size_t reserved=0;
public:
 uint8_t* data=nullptr;
 explicit GuardedBuffer(size_t logical){
  const auto pageValue=sysconf(_SC_PAGESIZE);
  if(pageValue<=0 || pageValue>1024*1024)throw std::bad_alloc();
  const auto page=static_cast<size_t>(pageValue);
  if(page==0 || logical>std::numeric_limits<size_t>::max()-padding-3*page)throw std::bad_alloc();
  const size_t writable=(logical+padding+page-1)/page*page;
  reserved=writable+2*page;
  mapping=mmap(nullptr,reserved,PROT_NONE,MAP_PRIVATE|MAP_ANON,-1,0);
  if(mapping==MAP_FAILED){mapping=nullptr;throw std::bad_alloc();}
  auto first=static_cast<uint8_t*>(mapping)+page;
  if(mprotect(first,writable,PROT_READ|PROT_WRITE)!=0){munmap(mapping,reserved);mapping=nullptr;throw std::bad_alloc();}
  // Tail padding ends exactly at an inaccessible page, not at allocator slack.
  data=first+writable-logical-padding;
  liveBytes.fetch_add(reserved);
 }
 ~GuardedBuffer(){if(mapping){if(munmap(mapping,reserved)==0)liveBytes.fetch_sub(reserved);}}
 GuardedBuffer(const GuardedBuffer&)=delete;
 GuardedBuffer& operator=(const GuardedBuffer&)=delete;
};
}
extern "C" int Kraken_Decompress(const uint8_t* source,int64_t sourceSize,uint8_t* destination,int64_t outputSize){
 lastError=0;
 if(!source||!destination||sourceSize<=0||outputSize<=0||static_cast<uint64_t>(sourceSize)>inputLimit||static_cast<uint64_t>(outputSize)>outputLimit){lastError=1;return -1;}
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
