using System.Globalization;
using System.Text.Json;

namespace Lantern.Core;

/// <summary>Only application-owned copy belongs here. File names, peer labels,
/// message bodies and preview data are never used as translation keys.</summary>
public static class UiText
{
    public const string Default="zh-Hans";
    private static readonly string[] Codes=["zh-Hans","zh-Hant","en","ja","ko"];
    private static volatile int selected;
    public static string Code=>Codes[selected];
    public static string SendFilter=>Code=="en"?T("发送方向"):T("发送");
    public static string ReceiveFilter=>Code=="en"?T("接收方向"):T("接收");
    public static bool Supported(string? code)=>code is "zh-Hans" or "zh-Hant" or "en" or "ja" or "ko";
    public static void Select(string? code)=>selected=code switch {"zh-Hant"=>1,"en"=>2,"ja"=>3,"ko"=>4,_=>0};
    public static void ReadPreference(string directory)
    {
        try
        {
            var file=new FileInfo(Path.Combine(directory,"settings.json"));
            if(!file.Exists||file.Length>32768)return;
            using var data=JsonDocument.Parse(File.ReadAllText(file.FullName));
            if(data.RootElement.TryGetProperty("language",out var value)&&value.ValueKind==JsonValueKind.String)Select(value.GetString());
        }
        catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException){}
    }
    public static (string Key,string Label)[] Options()=>[
        ("zh-Hans",T("简体中文")),("zh-Hant",T("繁体中文")),("en",T("英语")),("ja",T("日语")),("ko",T("韩语"))];
    private sealed class Catalog
    {
        public readonly Dictionary<string,string[]> Entries=new(StringComparer.Ordinal);
        public readonly Dictionary<string,string> Previous=new(StringComparer.Ordinal);
        public Catalog()
        {
            using var s=typeof(UiText).Assembly.GetManifestResourceStream("Lantern.UiText")!;
            using var reader=new StreamReader(s);
            string text=reader.ReadToEnd();
            using var parsed=JsonDocument.Parse(text.AsMemory(text.IndexOf('{'),text.LastIndexOf('}')-text.IndexOf('{')+1));
            foreach(var pair in parsed.RootElement.EnumerateObject())
            {
                var translations=pair.Value.EnumerateArray().Select(v=>v.GetString()!).ToArray();
                if(translations.Length!=4)continue;
                Entries.Add(pair.Name,translations);
                foreach(var v in translations)Previous.TryAdd(v,pair.Name);
            }
        }
    }
    private static readonly Lazy<Catalog> Data=new(()=>new Catalog());
    public static string T(string source)
    {
        int id=selected;
        if(id==0||source.Length==0)return source;
        string key=source.Trim();
        if(!Data.Value.Entries.TryGetValue(key,out var row))return source;
        if(source.Length==key.Length)return row[id-1];
        return source[..(source.Length-source.TrimStart().Length)]+row[id-1]+source[source.TrimEnd().Length..];
    }
    public static string F(FormattableString source)
    {
        var culture=CultureInfo.GetCultureInfo(Code);
        return string.Format(culture,T(source.Format),source.GetArguments());
    }
    // Older history contains rendered status strings. Translate only known status
    // fields, never user data, and keep diagnostic details out of display errors.
    private static readonly string[] StatusPrefixes=["已保存至","IPA 已校验，已存入","操作失败："];
    public static string Status(string? value)
    {
        if(string.IsNullOrEmpty(value))return "";
        var data=Data.Value;
        if(data.Entries.ContainsKey(value))return T(value);
        if(data.Previous.TryGetValue(value,out var key))return T(key);
        foreach(string prefix in StatusPrefixes)
        {
            if(!data.Entries.TryGetValue(prefix,out var forms))continue;
            foreach(string old in forms.Prepend(prefix))
                if(old.Length>0&&value.StartsWith(old,StringComparison.Ordinal))return T(prefix)+value[old.Length..];
        }
        return value;
    }
    public static string Error(string? message)
    {
        string s=Status(message);
        if(s.Contains("Connection refused",StringComparison.OrdinalIgnoreCase)||s.Contains("end of the stream",StringComparison.OrdinalIgnoreCase))
            return T("连接中断，请重试。");
        if(s.Contains("timed out",StringComparison.OrdinalIgnoreCase))return T("连接超时，请重试。");
        if(s is "File integrity failed" or "File length mismatch" or "File SHA-256 mismatch")return T("文件完整性校验失败。");
        if(s is "Device authentication failed" or "Device not paired" or "Unexpected device" or "Invalid identity")return T("设备身份验证失败，请重新配对。");
        if(s.StartsWith("PAKE ",StringComparison.Ordinal)||s=="Pairing unavailable")return T("配对码错误或已过期。");
        if(s.Length==0)return T("操作未完成，请再试一次。");
        if(Data.Value.Previous.ContainsKey(s)||Data.Value.Entries.ContainsKey(s))return s;
        if(selected==0&&s.Any(c=>c>='\u4e00'&&c<='\u9fff'))return s;
        int language=selected;
        if(language!=0&&Data.Value.Entries.Values.Any(row=>row[language-1].Length>=5&&s.StartsWith(row[language-1],StringComparison.Ordinal)))return s;
        return T("操作未完成，请再试一次。");
    }
    public static string Notes(string notes,string version)
    {
        if(selected==0||string.IsNullOrWhiteSpace(notes))return notes;
        var lines=new List<string>();
        foreach(var input in notes.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            string line=input.TrimStart('#','-','•','*',' ').Trim();
            if(line.StartsWith("AltStore Classic ",StringComparison.Ordinal))break;
            if(line.Length==0||line==version||line=="v"+version||line.StartsWith("Android versionCode ")||line.Contains("](https://")||line.StartsWith("闪传 Lantern "+version))continue;
            if(Data.Value.Entries.ContainsKey(line))lines.Add("• "+T(line));
            else if(Data.Value.Previous.ContainsKey(line))lines.Add("• "+Status(line));
        }
        return version+"\n"+(lines.Count>0?string.Join("\n",lines):T("此版本未提供当前语言的更新说明。"));
    }
}