package io.mirra.usb;

import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.Collections;

// Run the APK responder locally without a phone or a MediaProjection grant.
public final class DiscoveryChecks {
    public static void main(String[] args) throws Exception {
        InetAddress host = null;
        for (NetworkInterface link : Collections.list(NetworkInterface.getNetworkInterfaces())) {
            if (!link.isUp()) continue;
            for (InetAddress ip : Collections.list(link.getInetAddresses())) {
                if (ip instanceof Inet4Address && ip.isSiteLocalAddress()) host = ip;
            }
        }
        if (host == null) throw new IllegalStateException("No local IPv4 address");
        try (ServerSocket marker = new ServerSocket(); DatagramSocket client = new DatagramSocket(0,host)) {
            int port = 38572;
            Thread peer = new Thread(() -> Discovery.respond(marker,port,null));
            peer.setDaemon(true);
            peer.start();
            Thread.sleep(300);
            client.setSoTimeout(650);
            String nonce = "0123456789ABCDEF0123456789ABCDEF";
            for (String value : new String[]{"bad",nonce}) {
                byte[] data = ("MIRRA/1 FIND "+value).getBytes(StandardCharsets.US_ASCII);
                client.send(new DatagramPacket(data,data.length,host,port));
                DatagramPacket response = new DatagramPacket(new byte[128],128);
                try {
                    client.receive(response);
                    String received = new String(response.getData(),0,response.getLength(),StandardCharsets.US_ASCII);
                    if (!value.equals(nonce) || !received.equals("MIRRA/1 HERE "+nonce) ||
                        response.getPort()!=port || !response.getAddress().equals(host)) throw new AssertionError();
                } catch (SocketTimeoutException ex) { if (value.equals(nonce)) throw ex; }
            }
            marker.close();
            peer.join(1500);
            if (peer.isAlive()) throw new AssertionError("Listener did not stop");
            System.out.println("PASS: rejects malformed query, returns exact nonce, stops after session.");
            byte[] credential = new byte[32];
            new java.security.SecureRandom().nextBytes(credential);
            byte[] stored = Pairing.verifier(credential);
            byte[] request = new byte[33];
            request[0] = (byte)Pairing.RESUME;
            System.arraycopy(credential,0,request,1,credential.length);
            String pin = "00912345";
            if (!Pairing.authenticate(input(request),pin,stored)
                    || Pairing.authenticate(input(request),pin,null)
                    || Pairing.authenticate(input("99999999".getBytes(StandardCharsets.US_ASCII)),pin,stored)
                    || !Pairing.authenticate(input(pin.getBytes(StandardCharsets.US_ASCII)),pin,null)) throw new AssertionError();
            request[31] ^= 1;
            if (Pairing.authenticate(input(request),pin,stored)) throw new AssertionError();
            try (ServerSocket paired = new ServerSocket()) {
                Thread known = new Thread(() -> Discovery.respond(paired,port,stored));
                known.setDaemon(true);
                known.start();
                Thread.sleep(300);
                byte[] query = ("MIRRA/1 FIND "+nonce).getBytes(StandardCharsets.US_ASCII);
                client.send(new DatagramPacket(query,query.length,host,port));
                DatagramPacket reply = new DatagramPacket(new byte[100],100);
                client.receive(reply);
                byte[] base = ("MIRRA/1 HERE "+nonce).getBytes(StandardCharsets.US_ASCII);
                byte[] expected = Pairing.discoveryTag(base,stored);
                if (reply.getLength() != base.length + expected.length ||
                    !java.util.Arrays.equals(expected,java.util.Arrays.copyOfRange(reply.getData(),base.length,reply.getLength())))
                    throw new AssertionError();
                // Random test-only credential and response for the Windows interoperability test.
                if (args.length > 0) try (java.io.FileOutputStream out = new java.io.FileOutputStream(args[0])) {
                    out.write(credential);
                    out.write(reply.getData(),0,reply.getLength());
                }
            }
            System.out.println("PASS: correct PIN, trusted viewer, rejection after forgetting and paired discovery.");
        }
    }
    static java.io.DataInputStream input(byte[] bytes) {
        return new java.io.DataInputStream(new java.io.ByteArrayInputStream(bytes));
    }
}
