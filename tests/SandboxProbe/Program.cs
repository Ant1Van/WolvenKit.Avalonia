using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
var selected=args.Single();
Console.WriteLine("READ_SELECTED="+(File.ReadAllText(selected)=="safe fixture"));
bool write=false,read=false,network=false,exec=false;
try{File.WriteAllText(selected,"should be denied");}catch(UnauthorizedAccessException){write=true;}
try{File.ReadAllText(selected+".secret");}catch(UnauthorizedAccessException){read=true;}
try{using var socket=new Socket(SocketType.Stream,ProtocolType.Tcp);socket.Connect(IPAddress.Loopback,9);}catch(SocketException e){network=e.SocketErrorCode==SocketError.AccessDenied||e.NativeErrorCode is 1 or 13;}
try{using var process=Process.Start(new ProcessStartInfo("/usr/bin/true"){UseShellExecute=false});process?.WaitForExit();}catch(System.ComponentModel.Win32Exception e){exec=e.NativeErrorCode is 1 or 13;}
Console.WriteLine($"DENIED_WRITE={write} DENIED_OTHER_READ={read} DENIED_NETWORK={network} DENIED_EXEC={exec}");
return write&&read&&network&&exec?0:1;
