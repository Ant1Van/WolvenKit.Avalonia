#include "boundary.h"
#include <array>
#include <cassert>
#include <cstdio>
#include <climits>
int main(){
 std::array<unsigned char,128> source{}, output{};output.fill(0xCC);
 assert(WK_ResourcesDecompress(source.data(),8,output.data(),128)==-1);
 assert(WK_LiveAllocationBytes()==0);
 for(auto size:{-1LL,0LL,LLONG_MAX}){assert(Kraken_Decompress(source.data(),8,output.data(),size)==-1);for(auto b:output)assert(b==0xCC);}
 assert(Kraken_Decompress(nullptr,8,output.data(),128)==-1);
 assert(Kraken_Decompress(source.data(),-1,output.data(),128)==-1);
 assert(Kraken_Decompress(source.data(),LLONG_MAX,output.data(),128)==-1);
 assert(Kraken_Decompress(source.data(),8,output.data(),128)==-1);
 for(auto b:output)assert(b==0xCC);
 assert(WK_LiveAllocationBytes()==0);
 const std::array<unsigned char, 6> fill{0x8c, 0x06, 0x07, 0xff, 0xff, 0xa5};
 std::array<unsigned char, 4096 + 1> decoded{};
 decoded.fill(0xCC);
 assert(Kraken_Decompress(fill.data(), fill.size(), decoded.data(), 4096)==4096);
 for(size_t i=0;i<4096;++i)assert(decoded[i]==0xa5);
 assert(decoded.back()==0xCC);
 assert(WK_LastError()==0 && WK_LiveAllocationBytes()==0);
 decoded.fill(0xCC);
 assert(Kraken_Decompress(fill.data(), fill.size()-1, decoded.data(), 4096)==-1);
 for(auto b:decoded)assert(b==0xCC);
 assert(WK_LastError()==3 && WK_LiveAllocationBytes()==0);
 puts("PASS bounds, failure leaves destination unchanged, all native buffers released");
}
