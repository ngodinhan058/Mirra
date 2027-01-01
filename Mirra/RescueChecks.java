package io.mirra.usb;
import java.io.*;
import java.nio.file.*;
import java.util.*;

public class RescueChecks {
    public static void main(String[] args) throws Exception {
        byte[] exchange = Files.readAllBytes(Paths.get(args[0]));
        byte[] nonce = Arrays.copyOfRange(exchange,0,32);
        byte[] proof = Arrays.copyOfRange(exchange,32,exchange.length);
        String id = RescueProtocol.verify(nonce,proof);
        if (!id.equals(Files.readString(Paths.get(args[1])).trim())) throw new AssertionError();
        nonce[0]^=1;
        try { RescueProtocol.verify(nonce,proof); throw new AssertionError("replayed proof"); }
        catch (java.security.SignatureException expected) {}
        for (int length : new int[]{0,32,61,509,1021,16379,16380,16381,123456}) {
            byte[] frame = new byte[length];
            new Random(3).nextBytes(frame);
            ByteArrayOutputStream received=new ByteArrayOutputStream();
            RescueProtocol.send(new OutputStream() {
                public void write(int value) { throw new AssertionError(); }
                public void write(byte[] b) {
                    int n=(b[1]&255)*256+(b[2]&255);
                    if (b.length%64==0 || b.length>16384 || (b[0]&127)!=3 || n+3>b.length) throw new AssertionError();
                    received.write(b,3,n);
                    if ((b[0]<0) != (received.size()<length)) throw new AssertionError();
                }
            },3,frame);
            if (!Arrays.equals(received.toByteArray(),frame)) throw new AssertionError();
        }
        System.out.println("PASS: Windows identity verified, stale challenge rejected, USB frame boundaries");
    }
}
