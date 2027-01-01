using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Mirra;

// Pixel-only test transport. The first AOA interface is independent of ADB.
internal sealed class UsbCable : IDisposable
{
    const string Library = "libusb-1.0.dll";
    nint context, handle;
    bool claimed;
    byte input,output;
    [StructLayout(LayoutKind.Sequential)]
    struct DeviceDescriptor {
        public byte length,type;
        public ushort usb;
        public byte cls,sub,protocol,size;
        public ushort vendor,product,version;
        public byte maker,name,serial,configs;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Configuration {
        public byte length,type;
        public ushort total;
        public byte count,value,index,attrs,power;
        public nint interfaces,extra;
        public int extraLength;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Interface {
        public byte length,type,number,alternate,count,cls,sub,protocol,index;
        public nint endpoints,extra;
        public int extraLength;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Endpoint {
        public byte length,type,address,attrs;
        public ushort maxPacket;
        public byte interval,refresh,sync;
        public nint extra;
        public int extraLength;
    }
    [DllImport(Library)] static extern int libusb_init(out nint context);
    [DllImport(Library)] static extern void libusb_exit(nint context);
    [DllImport(Library)] static extern nint libusb_get_device_list(nint ctx,out nint list);
    [DllImport(Library)] static extern void libusb_free_device_list(nint list,int unref);
    [DllImport(Library)] static extern int libusb_get_device_descriptor(nint device,out DeviceDescriptor desc);
    [DllImport(Library)] static extern int libusb_get_active_config_descriptor(nint device,out nint config);
    [DllImport(Library)] static extern void libusb_free_config_descriptor(nint config);
    [DllImport(Library)] static extern int libusb_open(nint device,out nint handle);
    [DllImport(Library)] static extern int libusb_get_string_descriptor_ascii(nint handle,byte index,[Out] byte[] bytes,int length);
    [DllImport(Library)] static extern void libusb_close(nint handle);
    [DllImport(Library)] static extern int libusb_claim_interface(nint handle,int number);
    [DllImport(Library)] static extern int libusb_release_interface(nint handle,int number);
    [DllImport(Library)] static extern int libusb_control_transfer(nint handle,byte type,byte request,ushort value,ushort index,
        [In,Out] byte[] data,ushort length,uint timeout);
    [DllImport(Library)] static extern int libusb_bulk_transfer(nint handle,byte endpoint,[In,Out] byte[] data,
        int length,out int transferred,uint timeout);

    public UsbCable()
    {
        if (libusb_init(out context)<0) throw new IOException("Không mở được USB trên Windows.");
    }

    static bool Accessory(ushort product) => product is 0x2d00 or 0x2d01;
    internal bool Open(string? expected,bool accessoryOnly,out bool accessory)
    {
        accessory=false;
        nint count=libusb_get_device_list(context,out nint list);
        if (count<0) throw new IOException("Chưa đọc được danh sách USB.");
        try {
            nint candidate=0;
            DeviceDescriptor target=default;
            for (int i=0;i<count;i++) {
                nint device=Marshal.ReadIntPtr(list,i*IntPtr.Size);
                if (libusb_get_device_descriptor(device,out var desc)!=0 || desc.vendor!=0x18d1) continue;
                if (!Accessory(desc.product) && (accessoryOnly || desc.product is < 0x4ee0 or > 0x4eef)) continue;
                if (candidate!=0) throw new IOException("Chỉ cắm một Pixel khi thử cứu hộ.");
                candidate=device;
                target=desc;
            }
            if (candidate==0) return false;
            if (libusb_open(candidate,out var opened)<0) {
                if (accessoryOnly) return false;
                throw new IOException("Windows chưa mở được cổng Pixel. Kiểm tra cáp và trình điều khiển WinUSB.");
            }
            handle=opened;
            accessory=Accessory(target.product);
            if (!accessory && !string.IsNullOrEmpty(expected)) {
                byte[] buffer=new byte[256];
                int len=libusb_get_string_descriptor_ascii(handle,target.serial,buffer,buffer.Length);
                if (len<=0 || Encoding.ASCII.GetString(buffer,0,len)!=expected)
                    throw new IOException("Điện thoại không trùng với Pixel đã lưu. Kiểm tra lại thiết bị.");
            }
            if (accessory) Claim(candidate);
            return true;
        } finally { libusb_free_device_list(list,1); }
    }

    void Claim(nint device)
    {
        if (libusb_get_active_config_descriptor(device,out var config)<0)
            throw new IOException("Không đọc được cấu hình phụ kiện.");
        try {
            var c=Marshal.PtrToStructure<Configuration>(config);
            if (c.count==0 || c.interfaces==0) throw new IOException("Thiếu giao diện USB.");
            var first=Marshal.ReadIntPtr(c.interfaces);
            if (first==0) throw new IOException("Thiếu giao diện phụ kiện.");
            var iface=Marshal.PtrToStructure<Interface>(first);
            if (iface.number!=0 || iface.count!=2 || iface.endpoints==0)
                throw new IOException("Giao diện phụ kiện không tương thích.");
            for (int n=0;n<iface.count;n++) {
                var ep=Marshal.PtrToStructure<Endpoint>(iface.endpoints+n*Marshal.SizeOf<Endpoint>());
                if ((ep.attrs&3)!=2) continue;
                if ((ep.address&0x80)!=0) input=ep.address;
                else output=ep.address;
            }
            if (input==0 || output==0 || libusb_claim_interface(handle,0)!=0)
                throw new IOException("Windows không nhận cổng dữ liệu phụ kiện. Kiểm tra WinUSB trên giao diện AOA.");
            claimed=true;
        } finally { libusb_free_config_descriptor(config); }
    }

    internal int Protocol()
    {
        byte[] v=new byte[2];
        return libusb_control_transfer(handle,0xc0,51,0,0,v,2,1200)==2 ? v[0]+256*v[1] : 0;
    }
    public void Connect(string? serial,CancellationToken token)
    {
        if (!Open(serial,false,out bool accessory)) throw new IOException("Không thấy Pixel qua USB. Cắm cáp dữ liệu và mở khóa máy.");
        if (accessory) return;
        if (Protocol()<1) throw new IOException("Pixel chưa phản hồi chế độ phụ kiện USB.");
        string[] fields={"Mirra","Mirra Rescue","Cuu ho USB","1"};
        for (ushort i=0;i<fields.Length;i++) {
            token.ThrowIfCancellationRequested();
            var bytes=Encoding.UTF8.GetBytes(fields[i]+"\0");
            if (libusb_control_transfer(handle,0x40,52,0,i,bytes,(ushort)bytes.Length,1200)!=bytes.Length)
                throw new IOException("Không thể gửi tên phụ kiện.");
        }
        token.ThrowIfCancellationRequested();
        int rc=libusb_control_transfer(handle,0x40,53,0,0,Array.Empty<byte>(),0,1200);
        libusb_close(handle); handle=0;
        if (rc<0 && rc!=-4) throw new IOException("Pixel từ chối chế độ phụ kiện.");
        for (int i=0;i<40;i++) {
            if (token.WaitHandle.WaitOne(350)) token.ThrowIfCancellationRequested();
            if (Open(null,true,out _)) return;
        }
        throw new IOException("Windows chưa nhận phụ kiện AOA. Kiểm tra WinUSB và thông báo USB trên Pixel. Rút cáp rồi cắm lại để khôi phục.");
    }

    public void Send(byte[] message)
    {
        if (libusb_bulk_transfer(handle,output,message,message.Length,out int written,1200)<0 || written!=message.Length)
            throw new IOException("Đã mất đường truyền tới Pixel.");
    }
    public (int Kind,byte[] Data) Read(CancellationToken token,int seconds)
    {
        long until=Environment.TickCount64+seconds*1000;
        using var message=new MemoryStream();
        int kind=-1;
        byte[] block=new byte[16384];
        while (Environment.TickCount64<until) {
            token.ThrowIfCancellationRequested();
            int rc=libusb_bulk_transfer(handle,input,block,block.Length,out int n,450);
            if (rc==-7 && n==0) continue;
            if (rc<0 || n<3) throw new IOException("Cáp đã ngắt hoặc Pixel đã đóng phiên.");
            int type=block[0]&127;
            int length=block[1]*256+block[2];
            if ((kind!=-1 && kind!=type) || length+3>n || message.Length+length>2097152)
                throw new InvalidDataException("Dữ liệu cứu hộ không hợp lệ.");
            kind=type;
            message.Write(block,3,length);
            if (block[0]<128) return (kind,message.ToArray());
        }
        throw new IOException("Hết thời gian chờ. Mở Mirra USB, kiểm tra quyền Trợ năng và quyền dùng cáp.");
    }

    public void Dispose()
    {
        if (claimed) libusb_release_interface(handle,0);
        if (handle!=0) libusb_close(handle);
        if (context!=0) libusb_exit(context);
        claimed=false;
        handle=context=0;
    }
}
