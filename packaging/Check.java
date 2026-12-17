import java.io.BufferedReader;
import java.io.InputStreamReader;
import com.arkanoid.copybuffalo.Pc;

class Check {
    public static void main(String[] args) throws Exception {
        String json = new BufferedReader(new InputStreamReader(System.in)).readLine();
        var client = Pc.INSTANCE;
        var pairing = client.parseQr(json);
        if (pairing == null || client.parseQr(json.replace("tlsCode", "token")) != null)
            throw new Exception("QR protocol mismatch");
        int port = pairing.getPort();
        String code = pairing.getToken();
        String host = "127.0.0.1";
        if (new Pc.Pairing("..", port, code).getComplete() || new Pc.Pairing(host, 65536, code).getComplete())
            throw new Exception("Bad manual address or port accepted");
        if (client.ping(pairing) != null) throw new Exception("Pairing failed");
        if (client.ping(new Pc.Pairing(host, port, code.substring(0, 32) + "0".repeat(64))) == null)
            throw new Exception("Wrong certificate accepted");
        if (client.ping(new Pc.Pairing(host, port, "a".repeat(32) + code.substring(32))) != Pc.Error.REJECTED)
            throw new Exception("Wrong bearer accepted");
        if (new Pc.Pairing(host, port, code.substring(0, 32)).getComplete())
            throw new Exception("Legacy code accepted");
        System.out.println("PASS Windows QR, Kotlin parsing and TLS ping. Wrong pin, wrong bearer and old pairing rejected.");
    }
}
