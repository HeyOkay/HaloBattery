using System.Globalization;

namespace HaloBattery.Host.Surfaces;

/// <summary>UTF-16 input with grapheme-safe movement/deletion and selection.</summary>
internal sealed class NativeInlineEdit
{
    internal string Text {get;private set;} internal int Caret {get;private set;} internal int Anchor {get;private set;}
    internal int SelectionStart=>Math.Min(Caret,Anchor);internal int SelectionLength=>Math.Abs(Caret-Anchor);
    internal NativeInlineEdit(string text){Text=text;Caret=text.Length;Anchor=0;}
    internal void SelectAll(){Anchor=0;Caret=Text.Length;}
    internal void MoveTo(int position,bool extend){Caret=Math.Clamp(position,0,Text.Length);if(!extend)Anchor=Caret;}
    internal void Move(int direction,bool extend)
    {
        if(!extend&&SelectionLength>0){MoveTo(direction<0?SelectionStart:SelectionStart+SelectionLength,false);return;}
        var boundaries=StringInfo.ParseCombiningCharacters(Text).Append(Text.Length).ToArray();
        MoveTo(direction<0?boundaries.LastOrDefault(p=>p<Caret):boundaries.FirstOrDefault(p=>p>Caret,Text.Length),extend);
    }
    internal void Insert(string value){int start=SelectionStart;Text=Text[..start]+value+Text[(start+SelectionLength)..];Caret=Anchor=start+value.Length;}
    internal void Delete(bool backspace)
    {
        if(SelectionLength>0){Insert("");return;}
        int previous=Caret;Move(backspace?-1:1,true);if(previous!=Caret)Insert("");
    }
    internal string Selection=>Text.Substring(SelectionStart,SelectionLength);
}
