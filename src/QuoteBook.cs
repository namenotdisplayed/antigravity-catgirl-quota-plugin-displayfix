using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal sealed class QuoteBook {
    const string PreviousQuote="极其极其极其极其";
    const string RevisedQuote="极其极其极其极其极其";
    static readonly string[] builtIn={
        "好模型...", "爵士豪猫...", "你叫谁北美豆包！", "哈！",
        "如何发明新的化学元素", RevisedQuote, "哦猫猫...", "？！老吴！？",
        "别戳啦，戳我也不会涨额度", "再点一下我就去催谷歌重置！",
        "五小时一到，又是一条好猫", "额度还够，尽管使唤我！",
        "思考中……请勿拍打猫头", "在干活了在干活了！"
    };
    internal static string[] DefaultLines { get { return (string[])builtIn.Clone(); } }
    readonly string path;
    readonly Random random=new Random();
    string[] lines;
    string lastQuote;

    internal QuoteBook(string path){this.path=path;}
    internal IReadOnlyList<string> Lines {
        get{
            if(lines==null){
                try{
                    lines=path==null?builtIn:File.ReadAllLines(path).Where(s=>!string.IsNullOrWhiteSpace(s)).ToArray();
                    // Only upgrade a saved legacy list. New edits may deliberately use the old phrase.
                    if(path!=null && !File.Exists(path+".v2") && !lines.Contains(RevisedQuote)){
                        int index=Array.IndexOf(lines,PreviousQuote);
                        if(index>=0)lines[index]=RevisedQuote;
                    }
                }
                catch(FileNotFoundException){lines=builtIn;}
                catch(DirectoryNotFoundException){lines=builtIn;}
            }
            return lines;
        }
    }
    internal string Pick(){
        var choices=Lines.Select(s=>s.Trim()).Distinct(StringComparer.Ordinal).Where(s=>s!=lastQuote).ToArray();
        lastQuote=choices.Length==0?null:choices[random.Next(choices.Length)];
        return lastQuote;
    }
    internal void Save(string[] updated){
        if(path!=null){
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllLines(temp,updated);
                if(File.Exists(path))File.Replace(temp,path,null);
                else File.Move(temp,path);
                if(!File.Exists(path+".v2"))File.WriteAllText(path+".v2",string.Empty);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        lines=updated;
    }
}
