package io.mirra.usb;

import java.io.*;
import java.security.*;
import java.security.spec.X509EncodedKeySpec;
import java.util.Locale;

// USB only. Verify the PC's signature over a new challenge on every connection.
final class RescueProtocol {
    static String verify(byte[] nonce, byte[] proof) throws Exception {
        DataInputStream in = new DataInputStream(new ByteArrayInputStream(proof));
        if (in.readUnsignedByte() != 1 || nonce.length != 32) throw new IOException();
        int length = in.readUnsignedShort();
        if (length != 91 || proof.length > 180) throw new IOException();
        byte[] publicKey = new byte[length];
        in.readFully(publicKey);
        byte[] signature = new byte[in.available()];
        in.readFully(signature);
        PublicKey pc = KeyFactory.getInstance("EC").generatePublic(new X509EncodedKeySpec(publicKey));
        Signature verifier = Signature.getInstance("SHA256withECDSA");
        verifier.initVerify(pc);
        verifier.update(nonce);
        if (!verifier.verify(signature)) throw new SignatureException();
        StringBuilder code = new StringBuilder();
        for (byte b : MessageDigest.getInstance("SHA-256").digest(publicKey))
            code.append(String.format(Locale.US,"%02X",b & 255));
        return code.toString();
    }

    static void send(OutputStream out,int kind,byte[] data) throws IOException {
        // Each accessory transfer is <= 16 KiB. A short final USB packet
        // terminates the read on Windows even at a 64/512/1024 byte boundary.
        int offset=0;
        do {
            int n = Math.min(16380,data.length-offset);
            byte[] packet = new byte[n+3 + ((n+3)%64==0 ? 1 : 0)];
            packet[0] = (byte)(kind | (offset+n<data.length ? 128 : 0));
            packet[1] = (byte)(n>>8);
            packet[2] = (byte)n;
            System.arraycopy(data,offset,packet,3,n);
            out.write(packet);
            offset+=n;
        } while (offset<data.length);
    }
}
