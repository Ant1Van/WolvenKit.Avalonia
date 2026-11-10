#include "boundary.h"
#include <CommonCrypto/CommonDigest.h>
#include <vector>
#include <cstring>
#include <string>
#include <fstream>
#include <sstream>
#include <cassert>
#include <cstdio>
#include <thread>
#include <atomic>
static std::string digest(const std::vector<uint8_t>& data){unsigned char h[32];CC_SHA256(data.data(),(CC_LONG)data.size(),h);char out[65];for(int i=0;i<32;i++)snprintf(out+2*i,3,"%02X",h[i]);return out;}
int main(int argc,char**argv){
 if(argc!=3){fputs("usage: corpus-tests segments.tsv archive-root\n",stderr);return 2;}
 std::ifstream manifest(argv[1]);assert(manifest);
 std::string row;int count=0,decoded=0;std::vector<uint8_t> first;int64_t firstSize=0;std::string firstHash;
 while(std::getline(manifest,row)){
  std::istringstream parts(row);std::string relative,expected;uint64_t offset;uint32_t zsize,size;parts>>relative>>offset>>zsize>>size>>expected;
  assert(zsize<=32*1024*1024 && size<=32*1024*1024 && size>0);
  std::ifstream file(std::string(argv[2])+"/"+relative,std::ios::binary);assert(file);file.seekg(offset);
  std::vector<uint8_t> input(zsize),output(size);file.read((char*)input.data(),zsize);assert(file);
  if(zsize==size)output=input;
  else{
   uint32_t headerSize;memcpy(&headerSize,input.data()+4,4);assert(headerSize==size);
   auto result=Kraken_Decompress(input.data()+8,zsize-8,output.data(),size);assert(result==(int)size);decoded++;
   if(first.empty()){first.assign(input.begin()+8,input.end());firstSize=size;firstHash=expected;}
  }
  assert(digest(output)==expected);assert(WK_LiveAllocationBytes()==0);count++;
 }
 assert(count==1025 && decoded==904);
 std::atomic<int> successes{0};std::vector<std::thread> threads;
 for(int i=0;i<8;i++)threads.emplace_back([&]{for(int j=0;j<125;j++){std::vector<uint8_t> out(firstSize);assert(Kraken_Decompress(first.data(),first.size(),out.data(),firstSize)==firstSize);assert(digest(out)==firstHash);successes++;}});
 for(auto& t:threads)t.join();assert(successes==1000 && WK_LiveAllocationBytes()==0);
 printf("PASS corpus=%d compressed=%d concurrent-repeats=%d live-allocation-bytes=%llu\n",count,decoded,successes.load(),(unsigned long long)WK_LiveAllocationBytes());
}
