#include "boundary.h"
#include <array>
#include <cassert>
#include <cstdio>
#include <climits>
int main(){
 std::array<unsigned char,128> source{}, output{};output.fill(0xCC);
 for(auto size:{-1LL,0LL,LLONG_MAX}){assert(Kraken_Decompress(source.data(),8,output.data(),size)==-1);for(auto b:output)assert(b==0xCC);}
 assert(Kraken_Decompress(nullptr,8,output.data(),128)==-1);
 assert(Kraken_Decompress(source.data(),-1,output.data(),128)==-1);
 assert(Kraken_Decompress(source.data(),LLONG_MAX,output.data(),128)==-1);
 assert(Kraken_Decompress(source.data(),8,output.data(),128)==-1);
 for(auto b:output)assert(b==0xCC);
 assert(WK_LiveAllocationBytes()==0);
 puts("PASS bounds, failure leaves destination unchanged, all native buffers released");
}
