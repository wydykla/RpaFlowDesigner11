using System.Text;

namespace RpaFlowDesigner.Services;

/// <summary>
/// 轻量拼音工具：仅内置 RPA 命令名涉及的常用汉字映射，无需第三方依赖。
/// 输出形如 "dakai|dk"（全拼 + 首字母），供搜索框做拼音匹配。
/// 未收录的汉字会被跳过（不影响其它字段匹配）。
/// </summary>
public static class PinyinUtil
{
    // 覆盖 RPA 命令名中出现的常用汉字（全拼）。
    private static readonly Dictionary<char, string> Map = new()
    {
        {'打',"da"},{'开',"kai"},{'页',"ye"},{'面',"mian"},{'点',"dian"},{'击',"ji"},
        {'元',"yuan"},{'素',"su"},{'输',"shu"},{'入',"ru"},{'文',"wen"},{'本',"ben"},
        {'提',"ti"},{'取',"qu"},{'数',"shu"},{'据',"ju"},{'滚',"gun"},{'动',"dong"},
        {'等',"deng"},{'待',"dai"},{'截',"jie"},{'图',"tu"},{'关',"guan"},{'闭',"bi"},
        {'窗',"chuang"},{'获',"huo"},{'信',"xin"},{'息',"xi"},{'激',"ji"},{'活',"huo"},
        {'连',"lian"},{'接',"jie"},{'库',"ku"},{'执',"zhi"},{'行',"xing"},{'查',"cha"},
        {'询',"xun"},{'插',"cha"},{'更',"geng"},{'新',"xin"},{'删',"shan"},{'除',"chu"},
        {'移',"yi"},{'鼠',"shu"},{'标',"biao"},{'单',"dan"},{'双',"shuang"},{'右',"you"},
        {'拖',"tuo"},{'快',"kuai"},{'捷',"jie"},{'键',"jian"},{'创',"chuang"},{'建',"jian"},
        {'件',"jian"},{'夹',"jia"},{'复',"fu"},{'制',"zhi"},{'读',"du"},{'写',"xie"},
        {'列',"lie"},{'出',"chu"},{'发',"fa"},{'送',"song"},{'邮',"you"},{'下',"xia"},
        {'载',"zai"},{'附',"fu"},{'搜',"sou"},{'索',"suo"},{'工',"gong"},{'作',"zuo"},
        {'流',"liu"},{'节',"jie"},{'识',"shi"},{'别',"bie"},{'情',"qing"},{'感',"gan"},
        {'分',"fen"},{'析',"xi"},{'生',"sheng"},{'成',"cheng"},{'运',"yun"},{'程',"cheng"},
        {'序',"xu"},{'延',"yan"},{'迟',"chi"},{'系',"xi"},{'统',"tong"},{'脚',"jiao"},
        {'导',"dao"},{'定',"ding"},{'义',"yi"},{'函',"han"},{'口',"kou"},{'令',"ling"},
        {'命',"ming"},{'网',"wang"},{'浏',"liu"},{'览',"lan"},{'器',"qi"},{'子',"zi"},
        {'启',"qi"},{'时',"shi"},{'间',"jian"},{'跳',"tiao"},{'转',"zhuan"},{'继',"ji"},
        {'续',"xu"},{'循',"xun"},{'环',"huan"},{'条',"tiao"},{'捕',"bu"},{'异',"yi"},
        {'常',"chang"},{'触',"chu"},{'保',"bao"},{'存',"cun"}
    };

    /// <summary>返回 "全拼|首字母"，例如 "dakai|dk"。无任何汉字时返回空串。</summary>
    public static string GetPinyin(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var full = new StringBuilder();
        var initials = new StringBuilder();
        foreach (var ch in text)
        {
            if (Map.TryGetValue(ch, out var py))
            {
                full.Append(py);
                if (py.Length > 0) initials.Append(py[0]);
            }
        }
        if (full.Length == 0) return string.Empty;
        return full + "|" + initials;
    }
}
