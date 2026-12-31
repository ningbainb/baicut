using System.Globalization;
using System.Text;

namespace BaiCut.Core;

// Reading cues and local speech alignment adapted from DogSC v0.4.4
// StudioPrompterScript.swift. See third_party/dogsc/LICENSE (MIT).
public sealed class PrompterScript
{
    private readonly record struct Cue(int Offset,string Display,string Spoken);
    private readonly List<Cue> _cues=[];
    private string _previous="";
    public int Count=>_cues.Count;
    public int Index {get;private set;}
    public bool OffScript {get;private set;}
    public int Offset=>Count==0?0:_cues[Index].Offset;
    public string TextAt(int i)=>i>=0 && i<Count?_cues[i].Display:"";

    public PrompterScript(string text,int columns)
    {
        // Use UTF-16 offsets for the WinUI caret. A text element may contain
        // multiple code units, including joined emoji or a CR/LF pair.
        int limit=Math.Clamp(columns,5,20)*2;
        for(int at=0;at<text.Length;)
        {
            int end=at,clause=-1,word=-1,width=0;
            while(end<text.Length)
            {
                int n=StringInfo.GetNextTextElementLength(text.AsSpan(end));
                char ch=text[end];
                int units=ch<=127?1:2;
                if(width+units>limit)
                {
                    if(clause>at)end=clause;
                    else if(word>at && ch<128 && char.IsLetterOrDigit(ch))end=word;
                    break;
                }
                end+=n;
                width+=units;
                if("。！？!?；;\r\n…".Contains(ch) || ch=='.' && (end==text.Length || char.IsWhiteSpace(text[end])))break;
                if("，：:".Contains(ch) || ch==',' && (end==text.Length || !char.IsDigit(text[end])))clause=end;
                if(char.IsWhiteSpace(ch))word=end;
            }
            string line=text[at..end].Trim();
            if(line.Length>0)_cues.Add(new(at,line,Normalize(line)));
            at=end;
        }
    }

    public void Seek(int index)
    {
        Index=Math.Clamp(index,0,Math.Max(0,Count-1));
        _previous="";
        OffScript=false;
    }
    public void SeekOffset(int offset)
    {
        int lo=0,hi=Count;
        while(lo+1<hi)
        {
            int mid=(lo+hi)/2;
            if(_cues[mid].Offset<=offset)lo=mid;else hi=mid;
        }
        Seek(lo);
    }
    public static string Normalize(string text)
    {
        var result=new StringBuilder(text.Length);
        foreach(var rune in text.Normalize(NormalizationForm.FormKD).EnumerateRunes())
            if(Rune.IsLetterOrDigit(rune))result.Append(Rune.ToLowerInvariant(rune));
        return result.ToString();
    }

    // Whisper supplies overlapping, rolling snippets. Only the newest few
    // characters can finish a cue. An old prefix must not move the cursor.
    public void Hear(string fragment)
    {
        if(Count==0)return;
        string heard=Normalize(fragment);
        if(heard.Length==0 || heard==_previous)return;
        _previous=heard;
        var tail=heard.AsSpan(Math.Max(0,heard.Length-64));
        int best=0,position=Index;
        for(int step=0;step<=5;step++)
        {
            int i=step<5?Index+step:Index-1;
            if(i<0 || i>=Count)continue;
            var (rank,finished)=Match(_cues[i].Spoken,tail,Math.Abs(i-Index));
            if(rank<=best)continue;
            best=rank;
            position=Math.Min(Count-1,finished?i+1:i);
        }
        OffScript=best==0 && Index+1<Count && heard.Length>_cues[Index].Spoken.Length+8;
        if(best==0)return;
        Index=position;
        while(Index+1<Count && _cues[Index].Spoken.Length==0)Index++;
    }

    private readonly record struct Cell(int Score,int Hits,int Start);
    private static (int Rank,bool End) Match(string cue,ReadOnlySpan<char> heard,int distance)
    {
        bool wide=cue.Any(c=>c>127);
        int needed=distance==0?Math.Min(cue.Length,wide?4:7):wide?(distance==1?4:5):8;
        if(needed==0 || cue.Length<needed || heard.Length<needed || cue.Length>128)return default;
        Span<Cell> prior=stackalloc Cell[cue.Length+1],row=stackalloc Cell[cue.Length+1];
        prior.Clear();
        row[0]=default;
        int best=0;
        bool completed=false;
        for(int i=0;i<heard.Length;i++)
        {
            for(int j=0;j<cue.Length;j++)
            {
                bool same=heard[i]==cue[j];
                var diag=prior[j];
                var next=new Cell(diag.Score+(same?3:-2),diag.Hits+(same?1:0),diag.Score>0?diag.Start:i);
                int lag=heard.Length-1-i;
                if(lag<=2 && next.Hits>=needed && next.Score>=needed*2 && next.Hits*3>=(i+1-next.Start)*2)
                {
                    bool last=j==cue.Length-1;
                    int score=next.Score-lag*3+(last?1:0);
                    if(score>best){best=score;completed=last;}
                }
                var skip=prior[j+1].Score>row[j].Score?prior[j+1]:row[j];
                if(skip.Score-2>next.Score)next=skip with {Score=skip.Score-2};
                row[j+1]=next.Score>0?next:default;
            }
            var swap=prior;prior=row;row=swap;
        }
        return (best,completed);
    }
}
