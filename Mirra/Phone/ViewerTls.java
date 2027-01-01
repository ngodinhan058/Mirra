package io.mirra.usb;

import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import java.net.Socket;
import java.security.*;
import java.security.cert.X509Certificate;
import java.security.spec.ECGenParameterSpec;
import java.util.Locale;
import javax.net.ssl.*;

// Only expose the viewer certificate. Upgrades may still have the old EC key
// in AndroidKeyStore, which a generic KeyManager could select instead.
final class ViewerTls extends X509ExtendedKeyManager {
    private final String alias;
    private final PrivateKey key;
    private final X509Certificate certificate;
    final SSLContext context;
    final String code;

    ViewerTls(String alias) throws GeneralSecurityException, java.io.IOException {
        this.alias = alias;
        KeyStore store = KeyStore.getInstance("AndroidKeyStore");
        store.load(null);
        if (!store.containsAlias(alias)) {
            KeyPairGenerator keys = KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC,"AndroidKeyStore");
            // Conscrypt hashes the TLS transcript itself before asking Keystore to sign.
            keys.initialize(new KeyGenParameterSpec.Builder(alias,KeyProperties.PURPOSE_SIGN | KeyProperties.PURPOSE_VERIFY)
                .setDigests(KeyProperties.DIGEST_NONE, KeyProperties.DIGEST_SHA256,
                    KeyProperties.DIGEST_SHA384, KeyProperties.DIGEST_SHA512)
                .setAlgorithmParameterSpec(new ECGenParameterSpec("secp256r1")).build());
            keys.generateKeyPair();
        }
        certificate = (X509Certificate)store.getCertificate(alias);
        key = (PrivateKey)store.getKey(alias,null);
        if (certificate == null || key == null) throw new KeyStoreException("Missing viewer identity");
        byte[] hash = MessageDigest.getInstance("SHA-256").digest(certificate.getEncoded());
        StringBuilder fingerprint = new StringBuilder(16);
        for (int i=0;i<8;i++) fingerprint.append(String.format(Locale.US,"%02X",hash[i]));
        code = fingerprint.toString();
        context = SSLContext.getInstance("TLS");
        context.init(new KeyManager[]{this},null,null);
    }

    @Override public String chooseServerAlias(String type, Principal[] issuers, Socket socket) {
        return "EC".equals(type) ? alias : null;
    }
    @Override public String chooseEngineServerAlias(String type, Principal[] issuers, SSLEngine engine) {
        return chooseServerAlias(type,issuers,null);
    }
    @Override public String[] getServerAliases(String type, Principal[] issuers) {
        return "EC".equals(type) ? new String[]{alias} : null;
    }
    @Override public PrivateKey getPrivateKey(String name) { return alias.equals(name) ? key : null; }
    @Override public X509Certificate[] getCertificateChain(String name) {
        return alias.equals(name) ? new X509Certificate[]{certificate} : null;
    }
    @Override public String[] getClientAliases(String type, Principal[] issuers) { return null; }
    @Override public String chooseClientAlias(String[] types, Principal[] issuers, Socket socket) { return null; }
}
