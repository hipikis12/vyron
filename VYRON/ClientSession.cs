namespace Vyron;
public static class ClientSession {
 public static string ServerUrl {get;set;}=ServerConfig.Url;
 public static string Token {get;set;}=""; public static int UserId {get;set;} public static string Username {get;set;}="";

 /// <summary>v3.4: avatares e ícones enviados ao servidor vêm como caminho relativo ("/media/avatars/x.png").</summary>
 public static string MediaUrl(string? url)
 {
  if (string.IsNullOrWhiteSpace(url)) return "";
  return url.StartsWith('/') ? ServerUrl.TrimEnd('/') + url : url;
 }
}
