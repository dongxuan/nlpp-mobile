package dev.loveplus.content;

import android.content.Context;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.util.AtomicFile;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.security.KeyStore;
import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;

// One credential for the configured HTTPS endpoint. Only ciphertext and the
// provider-generated IV go to app-private storage, outside Android Auto Backup.
public final class CompanionCredential {
    private static final String ALIAS = "ltalk.connection.v1";
    private static final String SPEECH = "ltalk.speech.v1";
    private static final String MEMORY_MODELS = "ltalk.memory-models.v1";
    private static final String STORE = "AndroidKeyStore";
    private static final int IV_BYTES = 12;
    private static final int TAG_BITS = 128;

    private static AtomicFile file(Context context, String alias) throws IOException {
        File dir = context.getNoBackupFilesDir();
        if (dir == null) throw new IOException();
        return new AtomicFile(new File(dir, alias));
    }

    private static KeyStore store() throws Exception {
        KeyStore store = KeyStore.getInstance(STORE);
        store.load(null);
        return store;
    }

    private static SecretKey key(String alias, boolean create) throws Exception {
        SecretKey current = (SecretKey) store().getKey(alias, null);
        if (current != null || !create) return current;
        KeyGenerator generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, STORE);
        generator.init(new KeyGenParameterSpec.Builder(alias,
                KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
                .setKeySize(256)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build());
        return generator.generateKey();
    }

    public static synchronized String read(Context context, String endpoint) throws Exception {
        return readSlot(context, ALIAS, endpoint);
    }

    public static synchronized String readSpeech(Context context) throws Exception {
        if (!file(context, SPEECH).getBaseFile().exists()) return "";
        return readSlot(context, SPEECH, SPEECH);
    }

    public static synchronized String readMemoryModels(Context context) throws Exception {
        if (!file(context, MEMORY_MODELS).getBaseFile().exists()) return "";
        return readSlot(context, MEMORY_MODELS, MEMORY_MODELS);
    }

    public static synchronized void writeMemoryModels(Context context, String profile) throws Exception {
        writeSlot(context, MEMORY_MODELS, MEMORY_MODELS, profile);
    }

    public static synchronized void clearMemoryModels(Context context) throws Exception {
        clearSlot(context, MEMORY_MODELS);
    }

    private static String readSlot(Context context, String alias, String endpoint) throws Exception {
        byte[] data = file(context, alias).readFully();
        if (data.length <= IV_BYTES + TAG_BITS / 8) throw new IOException();
        Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
        cipher.init(Cipher.DECRYPT_MODE, key(alias, false), new GCMParameterSpec(TAG_BITS, data, 0, IV_BYTES));
        cipher.updateAAD(endpoint.getBytes(StandardCharsets.UTF_8));
        return new String(cipher.doFinal(data, IV_BYTES, data.length - IV_BYTES), StandardCharsets.UTF_8);
    }

    public static synchronized void write(Context context, String endpoint, String value) throws Exception {
        writeSlot(context, ALIAS, endpoint, value);
    }

    // The speech profile binds service addresses and credentials together.
    public static synchronized void writeSpeech(Context context, String profile) throws Exception {
        writeSlot(context, SPEECH, SPEECH, profile);
    }

    private static void writeSlot(Context context, String alias, String endpoint, String value) throws Exception {
        Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
        cipher.init(Cipher.ENCRYPT_MODE, key(alias, true));
        cipher.updateAAD(endpoint.getBytes(StandardCharsets.UTF_8));
        byte[] iv = cipher.getIV();
        if (iv.length != IV_BYTES) throw new IOException();
        byte[] encrypted = cipher.doFinal(value.getBytes(StandardCharsets.UTF_8));
        AtomicFile target = file(context, alias);
        FileOutputStream stream = target.startWrite();
        try {
            stream.write(iv);
            stream.write(encrypted);
            target.finishWrite(stream);
        } catch (Exception failure) {
            target.failWrite(stream);
            throw failure;
        }
        if (!value.equals(readSlot(context, alias, endpoint))) throw new IOException();
    }

    public static synchronized void clear(Context context) throws Exception {
        clearSlot(context, ALIAS);
    }

    public static synchronized void clearSpeech(Context context) throws Exception {
        clearSlot(context, SPEECH);
    }

    private static void clearSlot(Context context, String alias) throws Exception {
        AtomicFile target = file(context, alias);
        target.delete();
        KeyStore ks = store();
        if (ks.containsAlias(alias)) ks.deleteEntry(alias);
        if (target.getBaseFile().exists()) throw new IOException();
    }
}
