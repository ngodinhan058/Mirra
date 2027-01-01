package io.mirra.usb;

import java.io.*;
import java.nio.charset.StandardCharsets;
import java.security.*;
import javax.crypto.Mac;
import javax.crypto.spec.SecretKeySpec;

// PINs are never persisted. A phone remembers one verifier, not the desktop credential.
final class Pairing {
    static final int RESUME = 0x80;
    static byte[] verifier(byte[] credential) throws GeneralSecurityException {
        return MessageDigest.getInstance("SHA-256").digest(credential);
    }

    static boolean authenticate(DataInputStream in, String pin, byte[] remembered)
            throws IOException, GeneralSecurityException {
        int first = in.readUnsignedByte();
        if (first == RESUME) {
            if (remembered == null) return false;
            byte[] credential = new byte[32];
            in.readFully(credential);
            return MessageDigest.isEqual(verifier(credential),remembered);
        }
        if (first < '0' || first > '9') return false;
        byte[] digits = new byte[8];
        digits[0] = (byte)first;
        in.readFully(digits,1,7);
        return MessageDigest.isEqual(digits,pin.getBytes(StandardCharsets.US_ASCII));
    }

    static byte[] discoveryTag(byte[] reply, byte[] remembered) throws GeneralSecurityException {
        Mac mac = Mac.getInstance("HmacSHA256");
        mac.init(new SecretKeySpec(remembered,"HmacSHA256"));
        return mac.doFinal(reply);
    }
}
