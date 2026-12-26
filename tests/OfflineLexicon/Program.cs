using System;
using System.IO;
using System.Diagnostics;
using WarThunderChatTranslator.Helpers;

Directory.SetCurrentDirectory(AppContext.BaseDirectory);
Local(new OfflineLexicon("Dictionaries","Empty"));

static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
static void Local(OfflineLexicon lex){
 Check(lex.Count>=294,lex.Error??"count");
 string H(string m)=>lex.Hints(m,"zh-CN");
 Check(H("AFK_Master @AFK Femboy_77 flanking TRACKER noob123").Length==0,"boundary");
 Check(H("WE GOT   CARRIED").Contains("躺赢")&&!H("we got carried").Contains("带飞"),"longest");
 Check(H("фембои опять ЗАТАЩИЛИ").Contains("男娘")&&H("男の娘いる").Contains("男娘"),"multi");
 Check(H("barrel’s out").Contains("炮管坏了")&&H("NGL").Contains("说实话"),"normalize");
 Check(lex.Hints("afk","en")==""&&lex.Hints("afk","zh-TW")=="","target");
 Check(!H("ngl afk gg gj brb idk imho").Contains("imho"),"cap");
 var dir=Directory.CreateDirectory("local-"+Guid.NewGuid()).FullName;
 var file=Path.Combine(dir,"Custom.json");
 File.WriteAllText(file,"[{\"aliases\":[\"gg\"],\"zh-CN\":\"好游戏\"}]");
 var custom=new OfflineLexicon("Dictionaries",dir);
 Check(custom.Hints("gg","zh").Contains("好游戏"),"override");
 File.WriteAllText(file,"[{}]");
 Check(!custom.Reload()&&custom.Hints("gg","zh").Contains("好游戏"),"rollback");
 Check(new OfflineLexicon("Dictionaries",dir).Count>=294,"bad startup");
 File.Delete(file);Directory.Delete(dir);
 var timer=Stopwatch.StartNew();
 for(int i=0;i<10000;i++)H("Femboy_77 gg wp, his barrel's out");
 Console.WriteLine("PASS 10 checks, 10000 matches ms="+timer.ElapsedMilliseconds);
}
