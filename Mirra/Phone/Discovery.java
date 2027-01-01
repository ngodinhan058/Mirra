package io.mirra.usb;

import java.io.IOException;
import java.net.*;
import java.nio.charset.StandardCharsets;

final class Discovery {
    // Discovery runs only while the user is waiting for a viewer. Never advertise
    // the PIN, the certificate fingerprint, the device name or a persistent ID.
    static void respond(ServerSocket server, int port, byte[] remembered) {
        try (DatagramSocket socket = new DatagramSocket(port)) {
            socket.setSoTimeout(700);
            byte[] buffer = new byte[64];
            long nextReply = 0;
            while (!server.isClosed()) {
                DatagramPacket packet = new DatagramPacket(buffer,buffer.length);
                try { socket.receive(packet); }
                catch (SocketTimeoutException idle) { continue; }
                if (server.isClosed() || !packet.getAddress().isSiteLocalAddress()
                        || (System.nanoTime()/1000000L) < nextReply) continue;
                String text = new String(buffer,0,packet.getLength(),StandardCharsets.US_ASCII);
                if (!text.matches("MIRRA/1 FIND [A-F0-9]{32}")) continue;
                byte[] reply = text.replace(" FIND "," HERE ").getBytes(StandardCharsets.US_ASCII);
                if (remembered != null) {
                    byte[] tag = Pairing.discoveryTag(reply,remembered);
                    int length = reply.length;
                    reply = java.util.Arrays.copyOf(reply,length+tag.length);
                    System.arraycopy(tag,0,reply,length,tag.length);
                }
                socket.send(new DatagramPacket(reply,reply.length,packet.getAddress(),packet.getPort()));
                nextReply = (System.nanoTime()/1000000L)+100;
            }
        } catch (IOException | SecurityException | java.security.GeneralSecurityException unavailable) {
            // Manual IP entry and the TLS stream remain available.
        }
    }
}
