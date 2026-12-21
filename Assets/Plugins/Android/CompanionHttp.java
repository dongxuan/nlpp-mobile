package dev.loveplus.content;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.SocketTimeoutException;
import java.net.URL;
import java.net.UnknownHostException;
import java.nio.charset.StandardCharsets;
import javax.net.ssl.HttpsURLConnection;
import javax.net.ssl.SSLException;

// One short-lived worker per explicit request. Unity only reads the published state.
// Never forward credentials through a redirect or include response bodies in errors.
public final class CompanionHttp {
    // Android may apply the connect timeout separately to each resolved address.
    // Leave time for later addresses and the response within the 30s list deadline.
    private static final int CONNECT_TIMEOUT_MS = 3500;
    private volatile HttpsURLConnection active;
    private volatile boolean cancelled;
    private final Thread worker;
    private String response;
    private int code;
    private volatile String state = "connect";

    public CompanionHttp(String url, String key, String json, int timeoutMs, int maxBytes) {
        worker = new Thread(() -> request(url, key, json, timeoutMs, maxBytes), "CompanionHttp");
        worker.start();
    }

    public String state() { return state; }
    public int code() { return code; }
    public String response() { return response; }

    private void trace(String operation, String phase, long started) {
        System.out.println("NLPP-AI " + operation + " " + phase + " http=" + code
                + " elapsedMs=" + ((System.nanoTime() - started) / 1000000L));
    }

    public void cancel() {
        cancelled = true;
        worker.interrupt();
        HttpsURLConnection connection = active;
        // A disconnect can block while a read is in progress. Keep it off Unity's thread.
        if (connection != null)
            new Thread(connection::disconnect, "CompanionCancel").start();
    }

    private void request(String url, String key, String json, int timeoutMs, int maxBytes) {
        final long started = System.nanoTime();
        final String operation = json.isEmpty() ? "models" : "chat";
        HttpsURLConnection connection = null;
        // Only fixed stage names, HTTP status and elapsed time go to Android logcat.
        System.out.println("NLPP-AI " + operation + " begin");
        try {
            URL endpoint = new URL(url);
            if (!"https".equals(endpoint.getProtocol()) || endpoint.getUserInfo() != null) {
                state = "invalid";
                return;
            }
            connection = (HttpsURLConnection) endpoint.openConnection();
            active = connection;
            if (cancelled) return;
            connection.setInstanceFollowRedirects(false);
            connection.setUseCaches(false);
            connection.setConnectTimeout(Math.min(json.isEmpty() ? 6500 : CONNECT_TIMEOUT_MS, timeoutMs));
            connection.setReadTimeout(timeoutMs);
            connection.setRequestProperty("Authorization", "Bearer " + key);
            connection.setRequestProperty("Accept", "application/json");
            byte[] data = json.getBytes(StandardCharsets.UTF_8);
            if (data.length == 0) {
                connection.setRequestMethod("GET");
            } else {
                connection.setRequestMethod("POST");
                connection.setDoOutput(true);
                connection.setFixedLengthStreamingMode(data.length);
                connection.setRequestProperty("Content-Type", "application/json; charset=utf-8");
            }
            connection.connect();
            if (cancelled) return;
            trace(operation, "connected", started);
            if (data.length > 0) {
                state = "send";
                try (OutputStream out = connection.getOutputStream()) {
                    if (cancelled) return;
                    out.write(data);
                }
            }
            if (cancelled) return;
            state = "wait";
            trace(operation, state, started);
            code = connection.getResponseCode();
            if (code >= 200 && code < 300) {
                state = "read";
                trace(operation, state, started);
                try (InputStream in = connection.getInputStream()) {
                    ByteArrayOutputStream buffer = new ByteArrayOutputStream();
                    byte[] chunk = new byte[8192];
                    int count;
                    while (!cancelled && (count = in.read(chunk)) != -1) {
                        if (buffer.size() + count > maxBytes) {
                            state = "large";
                            return;
                        }
                        buffer.write(chunk, 0, count);
                    }
                    if (cancelled) return;
                    response = buffer.toString("UTF-8");
                }
            }
            state = "done";
        } catch (UnknownHostException e) {
            state = "dns";
        } catch (SocketTimeoutException e) {
            state = state + "-timeout";
        } catch (SSLException e) {
            state = "tls";
        } catch (SecurityException e) {
            state = "denied";
        } catch (Exception e) {
            state = state + "-failed";
        } finally {
            active = null;
            trace(operation, cancelled ? "cancelled-" + state : state, started);
            if (cancelled) state = "cancelled";
            if (connection != null) connection.disconnect();
        }
    }
}
