namespace BaiCut.Core;

// Names, field order, poster times and grouping follow DogSC's TitleScene
// and StickerCatalog (MIT, see third_party/dogsc). The drawings are native.
public sealed record TitlePreset(string Id,string Name,string Group,double Duration,double Poster,bool Overlay,
    string[] Words,string[] Fields,uint? Ink=null)
{
    public bool Animated=>true;
    public MotionCard Create()=>TitleCatalog.Build(this);
}
public static class TitleCatalog
{
    public static IReadOnlyList<TitlePreset> Titles {get;}=Array.AsReadOnly<TitlePreset>([
        new("opening","山野片名","动态标题",4,2.16,true,["去山那边","Beyond the Ridge","山野手记","01"],["片名","副标题","系列名","期数"]),
        new("typewriter","逐字敲入","动态标题",3.6,2.73,true,["它说，五分钟就到。"],["内容"]),
        new("comic","弹跳大字","动态标题",2.6,1.45,true,["还没到？！"],["内容"]),
        new("profile","人物名条","人物与地点",3.5,1.83,true,["阿白","本次领队  /  4 岁"],["姓名","身份"]),
        new("locationTag","地点标记","人物与地点",3.5,1.76,true,["风口营地","海拔 2,860 米"],["地点","描述"]),
        new("chapter","章节转场","场景与转场",3.6,1.94,false,["寻找信号","02","CHAPTER"],["章节名","章节编号","章节标记"]),
        new("bars","电视彩条","场景与转场",0.8,0.33,false,[""],["附加文字"]),
        new("interference","信号中断","场景与转场",1.8,1.01,false,["信号中断","NO SIGNAL"],["提示文字","副标题"]),
        new("blackout","过黑场","场景与转场",2.2,1.14,false,[""],["附加文字"]),
        new("countdown","胶片倒数","场景与转场",3.3,0.64,false,["3","2","1"],["第一拍","第二拍","第三拍"]),
        new("ending","拍立得片尾","场景与转场",4,2.82,false,["下次，换我带路。","领队  阿白    /    摄影  白剪","THE END","TRAIL NO. 01"],["结束语","署名","片尾标记","照片编号"]),
        new("puzzled","满头问号","接梗反应",1.2,0.76,false,["?"],["符号"]),
        new("insolent","大胆","接梗反应",1,0.55,false,["大胆"],["大字"]),
        new("notSure","你认真的？","接梗反应",1.6,1.14,false,["你认真的？"],["反问"]),
        new("stuck","当场宕机","接梗反应",1.7,1.24,false,["正在理解…","正在努力加载","没有响应","SYSTEM  /  01"],["进度提示","加载提示","错误提示","窗口标题"]),
        new("caw","冷场乌鸦","接梗反应",1.9,1.1,false,[""],["附加文字"]),
        new("rolling","笑不活了","接梗反应",1.35,0.86,false,["哈哈"],["背景大字"]),
        new("rewind","撤回一下","接梗反应",1.45,0.88,false,["等一下","◀◀  REW"],["暂停语","倒带标记"]),
        new("clowned","小丑竟是我","接梗反应",1.65,1.18,false,["小丑竟是我"],["自嘲"]),
        new("shieldUp","先叠个甲","叠甲声明",2.1,1.36,false,["先叠个甲","以下仅代表个人体验"],["标题","说明"]),
        new("placard","开个玩笑","叠甲声明",1.95,1.07,false,["刚才是开玩笑的","别当真呀"],["手举牌","小字"]),
        new("notice","严正声明","叠甲声明",2.55,1.77,false,["以上发言，仅代表","五秒前的我。","现已失效","严正声明","NO.  0005"],["第一行","第二行","印章","标题","编号"]),
        new("disclaim","保命小标","叠甲声明",2.5,1.4,true,["纯属调侃，请勿当真"],["角标文字"]),
        new("holdThree","长按三连","观众互动",3.2,2.16,true,["长按一键三连","三连成功！","点赞","投币","收藏"],["长按提示","成功提示","左侧按钮","中间按钮","右侧按钮"]),
        new("tapThree","轻点三连","观众互动",2.9,2.09,true,[""],["附加文字"]),
        new("thumbUp","点赞加一","观众互动",1.85,0.95,true,["+1"],["弹出文字"]),
        new("twoCoins","投两枚","观众互动",2.2,0.942,true,["投币"],["按钮文字"]),
        new("keepIt","收藏备用","观众互动",2.15,1.45,true,["先收藏，慢慢看"],["提示文字"]),
        new("followMe","关注提醒","观众互动",2.95,1.93,true,["白剪","一起研究好用的工具","关注","已关注"],["昵称","介绍","按钮文字","完成文字"]),
        new("moment","片刻之后","时间跳切",1.85,1.28,false,["片刻之后"],["时间文字"]),
        new("flipTime","分钟翻牌","时间跳切",2.2,1.55,false,["15","分钟后"],["数字（0–99）","单位"]),
        new("later","时间跳切","时间跳切",2.8,1.62,false,["两小时后"],["时间"])
    ]);

    private static TitlePreset S(string id,string group,string name,uint ink)=>new(id,name,group,2.7,1.25,true,[],[],ink);
    private static IEnumerable<TitlePreset> Pens()
    {
        string[] ids=["arrow","loopArrow","pointer","focus","encircle","underline","marker","steps","bubble"];
        string[] names=["指示箭头","回环箭头","指针点击","聚焦框","圈选重点","下划线","荧光笔","步骤编号","提示气泡"];
        string[] tags=["极简","手绘","立体"];
        for(int k=0;k<3;k++)
            for(int i=0;i<ids.Length;i++)
                yield return S("ink."+ids[i]+"."+((InkStyle)k).ToString().ToLowerInvariant(),"动态"+tags[k],names[i]+" · "+tags[k],
                    k==0?0x1067e8u:k==1?i==6?0xffdc29u:0xe94124u:0x8252f7u);
    }
    public static IReadOnlyList<TitlePreset> Stickers {get;}=Array.AsReadOnly<TitlePreset>([
        ..Pens(),
        S("arrowFine","指示箭头","斜向箭头",0xF34B38),
        S("arrowStraight","指示箭头","直线箭头",0x2767E9),
        S("arrowBold","指示箭头","粗箭头",0xF34B38),
        S("arrowDashed","指示箭头","虚线箭头",0x2767E9),
        S("arrowBoth","指示箭头","双向箭头",0x191C22),
        S("arrowOutline","指示箭头","描边箭头",0xF34B38),
        S("arrowUp","指示箭头","斜线箭头",0x191C22),
        S("arrowFast","指示箭头","加速箭头",0xF4901A),
        S("arrowArc","指示箭头","上弯箭头",0xF34B38),
        S("arrowBend","指示箭头","弧线箭头",0xF4901A),
        S("arrowLoop","指示箭头","环绕箭头",0x2767E9),
        S("arrowReturn","指示箭头","回转箭头",0x2767E9),
        S("arrowWave","指示箭头","波浪箭头",0xF34B38),
        S("arrowSweep","指示箭头","弧面箭头",0xF34B38),
        S("arrowElbow","指示箭头","直角箭头",0x2767E9),
        S("arrowDown","指示箭头","向下转折",0xF34B38),
        S("arrowTurn","指示箭头","双重转折",0x7946E3),
        S("arrowTrend","指示箭头","趋势箭头",0x269E72),
        S("arrowFork","指示箭头","分岔箭头",0x2767E9),
        S("arrowRoute","指示箭头","路径箭头",0x2767E9),
        S("pointer","鼠标指针","经典指针",0x191C22),
        S("click","鼠标指针","单击",0x2767E9),
        S("pointerOutline","鼠标指针","空心指针",0x191C22),
        S("pointerBlue","鼠标指针","彩色指针",0x7946E3),
        S("textCursor","鼠标指针","文字输入",0x191C22),
        S("crosshair","鼠标指针","瞄准",0xF34B38),
        S("hand","鼠标指针","手形指针",0x191C22),
        S("tap","鼠标指针","轻触",0x2767E9),
        S("point","鼠标指针","指引",0xF4901A),
        S("grab","鼠标指针","抓取",0x191C22),
        S("handRight","鼠标指针","向右",0x191C22),
        S("move","鼠标指针","移动",0x2767E9),
        S("box","重点标记","圆角矩形",0xF34B38),
        S("dashedBox","重点标记","虚线矩形",0x2767E9),
        S("circle","重点标记","椭圆",0xF34B38),
        S("corners","重点标记","四角框",0xF34B38),
        S("square","重点标记","圆角方框",0x2767E9),
        S("handles","重点标记","控制框",0x2767E9),
        S("dashedCircle","重点标记","虚线圆圈",0x7946E3),
        S("ring","重点标记","正圆",0xF34B38),
        S("locate","重点标记","定位",0x2767E9),
        S("dots","重点标记","点线圆圈",0x269E72),
        S("star","重点标记","星星",0xF4901A),
        S("heart","重点标记","爱心",0xF34B38),
        S("underline","划线强调","重点下划线",0xF34B38),
        S("dashes","划线强调","虚线",0x2767E9),
        S("marker","划线强调","荧光笔划",0xFFDC29),
        S("loop","划线强调","环形划线",0xF34B38),
        S("doubleLine","划线强调","双下划线",0xF34B38),
        S("dotted","划线强调","点线",0x191C22),
        S("scribble","划线强调","手绘圈",0xF34B38),
        S("wave","划线强调","波浪线",0xF34B38),
        S("zigzag","划线强调","折线",0x2767E9),
        S("swipe","划线强调","荧光笔",0x269E72),
        S("pencil","划线强调","铅笔",0xF4901A),
        S("pen","划线强调","钢笔",0x2767E9),
        S("step1","步骤编号","步骤一",0x2767E9),
        S("step2","步骤编号","步骤二",0x2767E9),
        S("step3","步骤编号","步骤三",0x2767E9),
        S("tile1","步骤编号","方形一",0xF4901A),
        S("tile2","步骤编号","方形二",0xF4901A),
        S("tile3","步骤编号","方形三",0xF4901A),
        S("ring1","步骤编号","描边一",0x191C22),
        S("ring2","步骤编号","描边二",0x191C22),
        S("ring3","步骤编号","描边三",0x191C22),
        S("index1","步骤编号","序号一",0x7946E3),
        S("index2","步骤编号","序号二",0x7946E3),
        S("index3","步骤编号","序号三",0x7946E3),
        S("speech","标注气泡","圆形气泡",0x7946E3),
        S("message","标注气泡","文本气泡",0x2767E9),
        S("speechOutline","标注气泡","描边气泡",0x191C22),
        S("conversation","标注气泡","对话气泡",0x269E72),
        S("quote","标注气泡","引号",0xF4901A),
        S("note","标注气泡","便签",0xFFDC29),
        S("tip","标注气泡","提示",0xF34B38),
        S("like","标注气泡","喜爱",0xF34B38),
        S("question","标注气泡","问答",0x7946E3),
        S("idea","标注气泡","灵感",0xF4901A),
        S("check","标注气泡","确认",0x269E72),
        S("pin","标注气泡","位置",0xF34B38),
        S("magnifier","演示效果","放大镜",0x2767E9),
        S("target","演示效果","聚光标记",0x191C22),
        S("soften","演示效果","柔化标记",0x2767E9),
        S("inspect","演示效果","局部放大标记",0x7946E3),
        S("pointAt","演示效果","指向",0x2767E9),
        S("screenSearch","演示效果","屏幕搜索",0x191C22),
        S("light","演示效果","提亮",0xF4901A),
        S("contrast","演示效果","对比",0x2767E9),
        S("grid","演示效果","取景框",0x2767E9),
        S("highlight","演示效果","局部突出标记",0x7946E3),
        S("dottedFrame","演示效果","虚线框",0x191C22),
        S("screen","演示效果","屏幕演示",0x2767E9)
    ]);

    public static TitlePreset? Find(string id)=>Titles.FirstOrDefault(x=>x.Id==id)??Stickers.FirstOrDefault(x=>x.Id==id);

    internal static MotionCard Build(TitlePreset preset)
    {
        if(preset.Ink is {} ink)return Sticker(preset,ink);
        const uint paper=0xfff9e8,white=0xffffff,black=0x15161a,lemon=0xffdb47,red=0xff513b,blue=0x1956df;
        const string mono="Consolas",serif="SimSun";
        var nodes=new List<TitleNode>();
        TitleSound sound=TitleSound.Snap;
        var v=preset.Words;
        void Letter(string text,double x,double y,double w,double h,uint c=white,double delay=.09,
            TitleEntrance effect=TitleEntrance.Rise,double angle=0,string font="Microsoft YaHei UI",
            TitleLoop loop=TitleLoop.None,double enter=.45,double until=0,int weight=800)
            =>nodes.Add(new(TitleShape.Text,text,x,y,w,h,c,effect,delay,enter,.16,angle,weight,Font:font,Loop:loop,Until:until));
        void Box(double x,double y,double w,double h,uint color,double r=.04,double delay=0,double angle=0,
            TitleEntrance effect=TitleEntrance.Wipe,double alpha=1,double until=0)
            =>nodes.Add(new(TitleShape.Box,"",x,y,w,h,color,effect,delay,.31,.15,angle,Radius:r,Opacity:alpha,Until:until));
        void Ground(uint color)=>Box(.5,.5,1,1,color,0,effect:TitleEntrance.Still);
        void Badge(string symbol,double x,double y,double size,uint color,double delay=0,TitleLoop loop=TitleLoop.None,
            double angle=0,TitleEntrance effect=TitleEntrance.Pop)=>nodes.Add(new(TitleShape.Icon,"",x,y,size*.57,size,color,
                effect,delay,.45,.15,angle,Symbol:symbol,Loop:loop));
        switch(preset.Id)
        {
            case "opening":
                sound=TitleSound.Air;
                Letter(v[0],.5,.445,.62,.238,paper,.22,font:serif);
                Letter(v[1],.5,.66,.49,.082,paper,.44,font:"Georgia",weight:400);
                Letter(v[2],.43,.24,.16,.059,paper,.05);
                Letter("Nº  "+v[3],.585,.24,.11,.058,lemon,.16,font:mono);
                Box(.5,.588,.36,.006,lemon,.5,.53,-1.2);
                break;
            case "profile":
                Box(.242,.79,.365,.194,black,.16,alpha:.91);
                Box(.076,.79,.009,.115,lemon,.45,.21);
                Letter(v[0],.226,.756,.25,.087,white,.12,TitleEntrance.Slide);
                Letter(v[1],.232,.839,.257,.049,paper,.24,weight:500);
                Badge("star",.39,.755,.059,lemon,.31);break;
            case "typewriter":
                sound=TitleSound.Type;
                Box(.5,.72,.66,.154,black,.06,alpha:.84);
                Letter(v[0],.49,.72,.57,.094,paper,.17,TitleEntrance.Type,font:mono,enter:2.23);
                nodes.Add(new(TitleShape.Box,"",.799,.72,.004,.087,lemon,TitleEntrance.Fade,2.3,Loop:TitleLoop.Blink));break;
            case "comic":
                sound=TitleSound.Spring;
                Badge("star",.707,.302,.23,red,.22,TitleLoop.Rattle);
                Letter(v[0],.507,.512,.756,.32,black,.045,TitleEntrance.Pop,-8,loop:TitleLoop.Rattle);
                Letter(v[0],.5,.49,.756,.32,lemon,.045,TitleEntrance.Pop,-8,loop:TitleLoop.Rattle);break;
            case "chapter":
                sound=TitleSound.Stamp;Ground(paper);
                Box(.5,.21,.81,.005,black);Box(.5,.795,.81,.005,black,.2,.32);
                Letter(v[0],.5,.544,.75,.24,black,.26,font:serif);
                Letter(v[1],.61,.324,.092,.085,red,.28,TitleEntrance.Pop,-5,mono);
                Letter(v[2],.444,.322,.18,.071,black,.16,TitleEntrance.Slide,font:mono);break;
            case "bars":
                sound=TitleSound.Film;Ground(black);
                uint[] bars=[0xeeeeee,0xfcdb26,0x22d5ed,0x3dd871,0xe544ca,0xe53529,0x254ddd];
                for(int k=0;k<7;k++)Box((k+.5)/7,.374,.145,.75,bars[k],0,.008*k,effect:TitleEntrance.Still);
                Box(.32,.875,.3,.25,white,0);Box(.571,.875,.2,.25,0x5a318c,0);break;
            case "interference":
                sound=TitleSound.Film;Ground(0x121521);
                for(int k=0;k<10;k++)nodes.Add(new(TitleShape.Box,"",.49,k*.096+.068,.66+.025*k,.004+(k%3)*.007,
                    k%2==0?0x51edfdu:0xff3a6fu,TitleEntrance.Scan,k*.044,.125,Opacity:.28,Loop:TitleLoop.Blink));
                Letter(v[0],.5,.44,.69,.227,white,.04,TitleEntrance.Scan,loop:TitleLoop.Rattle);
                Letter(v[1],.5,.619,.38,.079,lemon,.14,font:mono,loop:TitleLoop.Blink);break;
            case "blackout":Ground(0);sound=TitleSound.None;break;
            case "countdown":
                sound=TitleSound.Countdown;Ground(0xc8c4b9);
                Badge("ring",.5,.5,.8,black,effect:TitleEntrance.Still);
                Box(.5,.5,.002,1,black,0);Box(.5,.5,1,.004,black,0);
                for(int k=0;k<3;k++)Letter(v[k],.5,.5,.28,.48,black,1.1*k,TitleEntrance.Pop,font:mono,enter:.22,until:1.1*(k+1));
                nodes.Add(new(TitleShape.Line,"",.5,.5,.435,.006,red,TitleEntrance.Still,Loop:TitleLoop.Turn));break;
            case "locationTag":
                Box(.286,.738,.397,.165,black,.48,alpha:.81);
                Badge("pin",.145,.739,.143,red,.17,TitleLoop.Bob);
                Letter(v[0],.313,.704,.236,.077,white,.12,TitleEntrance.Slide);
                Letter(v[1],.315,.774,.242,.044,paper,.3,weight:500);break;
            case "ending":
                sound=TitleSound.Flash;Ground(0x1d2226);
                Box(.5,.5,.721,.795,paper,.012,.05,-3);
                Box(.497,.434,.665,.58,0x24473e,.01,.15,-3);
                Letter(v[0],.5,.441,.61,.16,paper,.45,angle:-3,font:serif);
                Letter(v[1],.53,.807,.475,.055,black,.56,angle:-3,weight:500);
                Letter(v[2],.492,.27,.216,.067,lemon,.23,angle:-3,font:mono);
                Letter(v[3],.719,.646,.174,.04,paper,.58,angle:-3,font:mono);break;
            case "puzzled":
                sound=TitleSound.Spring;Ground(0x253150);
                for(int k=0;k<3;k++)Letter(v[0],.31+.19*k,k==1?.39:.55,.205,.42,k==1?lemon:white,.12*k,
                    TitleEntrance.Pop,(k-1)*22,mono,TitleLoop.Bob,.24);break;
            case "insolent":
                sound=TitleSound.Stamp;Ground(0xb01c23);Box(.5,.16,.82,.01,lemon);Box(.5,.84,.82,.01,lemon);
                Letter(v[0],.5,.493,.75,.526,paper,0,TitleEntrance.Pop,-4,serif,TitleLoop.Rattle,.18);break;
            case "notSure":
                sound=TitleSound.Snap;Ground(0xf9d7df);Badge("question",.68,.279,.23,red,.3,TitleLoop.Rattle);
                Letter(v[0],.5,.54,.704,.235,black,.11,TitleEntrance.Slide,-5,loop:TitleLoop.Pulse);break;
            case "stuck":
                sound=TitleSound.Film;Ground(0x192132);Box(.5,.5,.57,.426,0x354460,.09);
                Letter(v[0],.5,.41,.438,.107,white,.05,TitleEntrance.Type,enter:.45);
                Box(.5,.535,.439,.029,black,.5);Box(.439,.535,.317,.029,0x43e5c8,.5,.21);
                Letter(v[1],.445,.627,.317,.053,paper,.4,until:1);Letter(v[2],.5,.627,.322,.069,lemon,1,TitleEntrance.Pop);
                Letter(v[3],.341,.231,.207,.041,white,.02,font:mono);break;
            case "caw":
                sound=TitleSound.Air;Ground(paper);
                Letter("•     •     •",.5,.54,.365,.25,black,.13,TitleEntrance.Type,enter:.9);
                Badge("bird",.5,.374,.164,black,0,TitleLoop.Drift);break;
            case "rolling":
                sound=TitleSound.Spring;Ground(lemon);
                for(int k=0;k<5;k++)Letter(v[0],.17+.16*k,k%2==0?.38:.657,.262,.224,k%2==0?black:red,k*.124,
                    TitleEntrance.Pop,k*6-15,loop:TitleLoop.Rattle,enter:.27);break;
            case "rewind":
                sound=TitleSound.Film;Ground(0x1a1925);
                Letter(v[0],.5,.5,.62,.24,paper,.11,TitleEntrance.Slide,loop:TitleLoop.Rattle);
                Letter(v[1],.2,.2,.23,.079,red,.02,font:mono,loop:TitleLoop.Blink);break;
            case "clowned":
                sound=TitleSound.Spring;Ground(0xfee8bb);Badge("heart",.5,.381,.24,red,.05,TitleLoop.Pulse);
                Letter(v[0],.5,.648,.647,.156,black,.26,TitleEntrance.Pop,-4,loop:TitleLoop.Bob);break;
            case "shieldUp":
                sound=TitleSound.Stamp;Ground(0x26333f);Badge("shield",.5,.288,.282,lemon,.06);
                Letter(v[0],.5,.549,.65,.184,paper,.2,TitleEntrance.Pop);
                Letter(v[1],.5,.721,.462,.082,lemon,.37);break;
            case "placard":
                sound=TitleSound.Tap;Ground(0x274f48);Box(.5,.738,.05,.52,0xc49b6d);
                Box(.5,.464,.68,.486,paper,.09,.09,-4,TitleEntrance.Rise);
                Letter(v[0],.5,.41,.573,.145,black,.23,angle:-4);
                Letter(v[1],.506,.563,.349,.091,red,.37,TitleEntrance.Pop,-4);break;
            case "notice":
                sound=TitleSound.Stamp;Ground(paper);Box(.5,.326,.69,.006,red);
                Letter(v[0],.48,.465,.614,.124,black,.24,font:serif);
                Letter(v[1],.48,.615,.614,.136,black,.41,font:serif);
                Letter(v[2],.724,.74,.263,.102,red,1.01,TitleEntrance.Pop,-12);
                Letter(v[3],.5,.226,.438,.116,red,.06);Letter(v[4],.246,.787,.18,.05,black,.17,font:mono);break;
            case "disclaim":
                Box(.737,.876,.437,.105,black,.5,alpha:.85);Badge("shield",.564,.876,.069,lemon,.14);
                Letter(v[0],.758,.876,.314,.052,white,.16,TitleEntrance.Slide);break;
            case "holdThree":case "tapThree":
                sound=TitleSound.Tap;
                bool hold=preset.Id=="holdThree";
                Box(.5,.745,.5,.319,black,.23,alpha:.88);
                string[] symbols=["like","coin","star"];
                for(int k=0;k<3;k++)
                {
                    Badge(symbols[k],.355+.145*k,.713,.13,lemon,.12+.38*k,TitleLoop.Pulse);
                    if(hold)Letter(v[k+2],.355+.145*k,.823,.097,.051,paper,.23+.38*k);
                }
                if(hold){Letter(v[0],.5,.489,.361,.086,white,.05,until:1.72);Letter(v[1],.5,.489,.34,.092,lemon,1.76,TitleEntrance.Pop);}
                break;
            case "thumbUp":
                sound=TitleSound.Spring;Badge("like",.72,.653,.246,blue,.03,TitleLoop.Pulse);
                Badge("heart",.796,.493,.1,red,.25,TitleLoop.Bob);
                Letter(v[0],.821,.621,.144,.125,lemon,.31,TitleEntrance.Pop,-9,mono);break;
            case "twoCoins":
                sound=TitleSound.Tap;Badge("coin",.45,.628,.232,lemon,.08,TitleLoop.Bob,-12,TitleEntrance.Spin);
                Badge("coin",.55,.643,.2,lemon,.34,TitleLoop.Bob,15,TitleEntrance.Spin);
                Letter(v[0],.5,.8,.23,.079,white,.45);break;
            case "keepIt":
                sound=TitleSound.Flash;Box(.5,.777,.403,.132,black,.35,alpha:.89);
                Badge("star",.352,.777,.092,lemon,.23,TitleLoop.Pulse,0,TitleEntrance.Spin);
                Letter(v[0],.531,.777,.268,.069,white,.28);break;
            case "followMe":
                sound=TitleSound.Tap;Box(.5,.798,.566,.191,white,.24);Badge("heart",.277,.799,.106,red,.14,TitleLoop.Pulse);
                Letter(v[0],.429,.76,.254,.076,black,.18);Letter(v[1],.431,.838,.276,.049,black,.28,weight:500);
                Box(.679,.796,.137,.092,red,.5,.2,until:1.59);Box(.679,.796,.137,.092,black,.5,1.55);
                Letter(v[2],.679,.796,.116,.058,white,.26,until:1.55);Letter(v[3],.679,.796,.116,.058,white,1.58,TitleEntrance.Pop);break;
            case "moment":
                sound=TitleSound.Film;Ground(0x234340);Badge("ring",.5,.49,.747,0x76ada1,.06,TitleLoop.Pulse);
                Letter(v[0],.5,.49,.573,.19,paper,.21,TitleEntrance.Fade,font:serif);break;
            case "flipTime":
                sound=TitleSound.Countdown;Ground(0x17181b);Box(.383,.5,.275,.44,0x34363c,.08);
                Letter(v[0],.383,.5,.236,.36,paper,.03,TitleEntrance.Wipe,font:mono);
                Box(.383,.5,.275,.008,0x161616,0,.08);
                Letter(v[1],.687,.525,.266,.124,paper,.38,TitleEntrance.Slide);break;
            default:
                sound=TitleSound.Film;Ground(0x26558b);Badge("light",.5,.282,.197,lemon,.07,TitleLoop.Bob);
                Letter(v[0],.5,.545,.741,.218,white,.19,TitleEntrance.Type,font:serif,enter:.84);
                Box(.5,.717,.46,.008,lemon,.45,.63);break;
        }
        return new TitleArt(preset.Id,nodes.ToArray(),preset.Duration,preset.Poster,sound,Primary:!preset.Overlay).Card(preset.Name);
    }

    private static MotionCard Sticker(TitlePreset p,uint ink)
    {
        if(p.Id.StartsWith("ink.",StringComparison.Ordinal))
        {
            var keys=p.Id.Split('.');var pen=Enum.Parse<InkStyle>(keys[2],true);
            string id=keys[1];
            var (symbol,duration,aspect)=id switch
            {
                "arrow"=>("arrowStraight",.85,2.14),"loopArrow"=>("arrowLoop",1.2,2.5),
                "pointer"=>("click",1.25,1d),"focus"=>("box",.88,2.24),"encircle"=>("circle",1.09,pen==InkStyle.Minimal?1d:1.54),
                "underline"=>("underline",1d,3.8),"marker"=>("marker",.93,3.84),"steps"=>("steps",1.3,3.8),_=>("speech",.91,2.14)
            };
            bool path=id is "arrow" or "loopArrow";
            var main=new TitleNode(path?TitleShape.Arrow:TitleShape.Icon,Width:.975,Height:.975,Color:ink,
                Entrance:id is "pointer" or "bubble"?TitleEntrance.Pop:TitleEntrance.Wipe,Enter:duration,Exit:.175,
                Symbol:symbol,Stroke:pen switch{InkStyle.Gloss=>.114,InkStyle.Sketch=>.083,_=>.044},
                Bend:id=="loopArrow"?-.26:path&&pen!=InkStyle.Minimal?-.18:0,
                StartX:.084,StartY:path?.712:.5,EndX:.91,EndY:path?.29:.5,Radius:pen==InkStyle.Sketch?.044:.21,
                Loop:id=="pointer"?TitleLoop.Pulse:TitleLoop.None,Pen:pen);
            TitleNode[] list=id switch
            {
                "steps"=>[main,new(TitleShape.Text,"1     2     3",Width:.914,Height:.655,Entrance:TitleEntrance.Type,Delay:.135,Enter:1.21)],
                "bubble"=>[main,new(TitleShape.Text,"点这里",Y:.437,Width:.75,Height:.443,Entrance:TitleEntrance.Pop,Delay:.155)],
                _=>[main]
            };
            return new TitleArt(p.Id,list,p.Duration,1.63,Sticker:true,Aspect:aspect).Card(p.Name);
        }
        bool arrow=p.Group=="指示箭头",line=p.Group=="划线强调",box=p.Group=="重点标记";
        bool level=p.Id is "arrowStraight" or "arrowBoth" or "arrowFast" or "arrowBold" or "arrowWave" or "arrowDashed";
        double y=p.Id=="arrowDown"?.1:level?.5:.78;
        double bend=p.Id switch{"arrowArc" or "arrowSweep" or "arrowReturn"=>-.52,"arrowBend" or "arrowLoop" or "arrowTurn"=>.47,_=>0};
        var intro=arrow||line?TitleEntrance.Wipe:box?TitleEntrance.Fade:TitleEntrance.Pop;
        var loop=p.Id switch
        {
            "click" or "target" or "locate" or "like" or "heart" or "tap"=>TitleLoop.Pulse,
            "hand" or "handRight" or "point" or "pin" or "pointer" or "arrowUp" or "arrowDown"=>TitleLoop.Bob,
            "textCursor" or "light"=>TitleLoop.Blink,
            "star" or "question" or "idea"=>TitleLoop.Rattle,
            _=>TitleLoop.None
        };
        double sx=p.Id is "arrowUp" or "arrowDown"?.5:.09,ex=sx==.5?.5:.91;
        var node=new TitleNode(arrow?TitleShape.Arrow:TitleShape.Icon,"",.5,.5,.98,.98,ink,intro,0,.32,.2,
            Symbol:p.Id,Stroke:p.Id switch{"arrowBold"=>.105,"arrowFine"=>.029,"ring"=>.077,_=>.046},
            Bend:bend,StartX:sx,StartY:y,EndX:ex,EndY:1-y,Loop:loop);
        return new TitleArt(p.Id,[node],p.Duration,p.Poster,Sticker:true,
            Aspect:line?4.2:arrow&&sx!=.5?1.75:box&&p.Id.Contains("ox",StringComparison.Ordinal)?1.62:1).Card(p.Name);
    }
}
