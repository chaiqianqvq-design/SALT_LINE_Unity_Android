using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SaltLine
{
    // A signed, same-size UDP echo for lobby estimates. No game or session data is sent here.
    internal sealed class RoomLatency : IDisposable
    {
        const int PayloadSize=32;
        readonly UdpClient socket;
        readonly CancellationTokenSource shutdown=new CancellationTokenSource();

        RoomLatency(UdpClient socket,string hostCredential)
        {
            this.socket=socket;
            _=Listen(Encoding.UTF8.GetBytes(hostCredential),shutdown.Token);
        }

        public static RoomLatency Start(int port,string hostCredential)
        {
            try { return new RoomLatency(new UdpClient(port),hostCredential); }
            catch(SocketException) { return null; }
        }

        async Task Listen(byte[] key,CancellationToken cancellation)
        {
            using(var mac=new HMACSHA256(key))
                try
                {
                    while(!cancellation.IsCancellationRequested)
                    {
                        UdpReceiveResult message=await socket.ReceiveAsync().ConfigureAwait(false);
                        if(IsValid(message.Buffer,mac))
                            await socket.SendAsync(message.Buffer,PayloadSize,message.RemoteEndPoint).ConfigureAwait(false);
                    }
                }
                catch(ObjectDisposedException) {}
                catch(SocketException) {}
        }

        static bool IsValid(byte[] buffer,HMACSHA256 mac)
        {
            if(buffer.Length!=PayloadSize)return false;
            uint expires=((uint)buffer[12]<<24)|((uint)buffer[13]<<16)|((uint)buffer[14]<<8)|buffer[15];
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if(expires<now-5 || expires>now+25)return false;
            byte[] expected=mac.ComputeHash(buffer,0,16);
            int different=0;
            for(int i=0;i<16;i++)different|=expected[i]^buffer[16+i];
            return different==0;
        }

        public static async Task<int> Measure(string address,int port,string challenge)
        {
            if(!IPAddress.TryParse(address,out IPAddress ip)) return -1;
            try
            {
                byte[] payload=Convert.FromBase64String(challenge);
                if(payload.Length!=PayloadSize)return -1;
                using(var client=new UdpClient(ip.AddressFamily))
                {
                    client.Connect(ip,port);
                    await client.SendAsync(payload,payload.Length).ConfigureAwait(false);
                    var clock=Stopwatch.StartNew();
                    Task<UdpReceiveResult> receive=client.ReceiveAsync();
                    if(await Task.WhenAny(receive,Task.Delay(1100)).ConfigureAwait(false)!=receive)
                    {
                        // Dispose closes the socket and finishes the pending receive.
                        _=receive.ContinueWith(t=>{var observed=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                        return -1;
                    }
                    byte[] echoed=(await receive.ConfigureAwait(false)).Buffer;
                    if(echoed.Length!=payload.Length)return -1;
                    for(int i=0;i<payload.Length;i++)if(echoed[i]!=payload[i])return -1;
                    return Math.Max(1,(int)clock.ElapsedMilliseconds);
                }
            }
            catch(FormatException) {return -1;}
            catch(SocketException) {return -1;}
            catch(ObjectDisposedException) {return -1;}
        }

        public void Dispose()
        {
            shutdown.Cancel();
            socket.Dispose();
            shutdown.Dispose();
        }
    }
}
