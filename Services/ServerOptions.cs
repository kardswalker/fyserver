using System.Text.Json;
using fyserver.Models;
using fyserver.Serialization;

namespace fyserver.Services;

/// <summary>
/// 鏈嶅姟鍣ㄨ繍琛岄厤缃紙绔彛/鍦板潃/鍙嶄綔寮婂紑鍏筹級銆侶TTP 涓?WebSocket 鍏辩敤 portHttp 绔彛銆?
/// 鍏煎鏃?setting.json锛圫ystem.Text.Json 璇诲彇锛屽瓧娈靛悕淇濇寔鍘熸牱锛夈€?
/// </summary>
public class ServerOptions
{
    public int portHttp { get; set; } = 5231;
    public string listenIp { get; set; } = "0.0.0.0";
    public int? publicPortHttp { get; set; }
    public bool bancheat { get; set; } = false;
    public string ip { get; set; } = "127.0.0.1";
    /// <summary>客户端收到的对外 HTTP 协议；HTTPS 通告时 WebSocket 地址自动使用 WSS。</summary>
    public string publicScheme { get; set; } = "http";
    /// <summary>玩家接口要求服务端签名的令牌，卡组与匹配接口校验本人身份。仅在客户端不兼容时关闭。</summary>
    public bool strictPlayerAuth { get; set; } = true;
    /// <summary>首次登录记录客户端密码的哈希，之后同一账号必须提供相同密码。仅在客户端密码会变化时关闭。</summary>
    public bool bindDevicePassword { get; set; } = true;
    /// <summary>绠＄悊 API 瀵嗛挜锛涗负绌烘椂绠＄悊鎺ュ彛浠呭厑璁?loopback 璁块棶銆?/summary>
    public string adminApiKey { get; set; } = "";

    // 鐩戝惉鍦板潃鍥哄畾 0.0.0.0锛堜笌鍘熷疄鐜颁竴鑷达級锛汻 鐗堟湰鐢ㄩ厤缃殑 ip 鐢熸垚瀹㈡埛绔彲杈惧湴鍧€锛圚TTP 涓?WebSocket 鍚堝苟鍒板悓涓€绔彛锛?
    // WebSocket 涓嶅啀鍗曠嫭鐩戝惉绔彛锛氬鎴风鐩磋繛 HTTP 绔彛鐨勬牴璺緞鍗囩骇锛坵s://<ip>:<portHttp>/锛?
    public string GetAddressHttp() => $"http://{listenIp}:{portHttp}";
    public string GetAddressHttpR() => $"{GetPublicHttpScheme()}://{ip}{GetPublicPortSuffix()}";
    public string GetAddressWsR() => $"{(string.Equals(publicScheme, "https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws")}://{ip}{GetPublicPortSuffix()}/";

    private string GetPublicHttpScheme() => string.Equals(publicScheme, "https", StringComparison.OrdinalIgnoreCase) ? "https" : "http";
    private string GetPublicPortSuffix() => publicPortHttp is > 0 ? $":{publicPortHttp.Value}" : "";

    /// <summary>璇诲彇 ./setting.json锛涗笉瀛樺湪鍒欏啓涓€浠介粯璁ら厤缃€?/summary>
    public void ReadFromFile()
    {
        const string path = "./setting.json";
        if (!File.Exists(path))
        {
            Write();
            return;
        }

        var loaded = JsonSerializer.Deserialize(File.ReadAllText(path), ConfigJsonContext.Default.ServerOptions);
        if (loaded == null)
        {
            Write();
            return;
        }

        portHttp = loaded.portHttp;
        listenIp = loaded.listenIp;
        publicPortHttp = loaded.publicPortHttp;
        ip = loaded.ip;
        publicScheme = string.Equals(loaded.publicScheme, "https", StringComparison.OrdinalIgnoreCase) ? "https" : "http";
        bancheat = loaded.bancheat;
        strictPlayerAuth = loaded.strictPlayerAuth;
        bindDevicePassword = loaded.bindDevicePassword;
        adminApiKey = loaded.adminApiKey ?? "";
    }

    public void Write()
    {
        File.WriteAllText("./setting.json", JsonSerializer.Serialize(this, ConfigJsonContext.Default.ServerOptions));
    }
}
