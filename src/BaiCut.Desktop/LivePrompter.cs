using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private sealed partial class ScriptWindow
    {
        private Button? _voiceButton;
        private bool _voiceArmed;
        private readonly Border _readingLine=new(){IsHitTestVisible=false,VerticalAlignment=VerticalAlignment.Top,
            CornerRadius=new(7),Visibility=Visibility.Collapsed,Background=Ink(0x4288F2,38)};
        private CancellationTokenSource? _speechStop;
        private Task _speechTask=Task.CompletedTask;
        private volatile bool _hearing;
        private int _epoch,_readOffset,_startOffset;
        private int Epoch()=>_hearing?Volatile.Read(ref _epoch):-1;
        private void UpdateVoiceButton()
        {
            if(_voiceButton==null)return;
            string name=!_voiceArmed?Ui("开启语音跟行"):_hearing?Ui("关闭语音跟行"):Ui("关闭语音跟行（等待麦克风录制）");
            if(AutomationProperties.GetName(_voiceButton)!=name)
            {
                _voiceButton.Content=_owner.Icon("mic",_voiceArmed?_owner.Accent:_owner.Secondary,15);
                _voiceButton.Background=_voiceArmed?_owner.Wash:Empty;
                AutomationProperties.SetName(_voiceButton,name);
                ToolTipService.SetToolTip(_voiceButton,name);
            }
            if(_cardMode)
            {
                if(AutomationProperties.GetName(_listen)!=name)
                {
                    _listen.Content=_owner.Icon("mic",_voiceArmed?Ink(0x8ED0FF):Ink(0xffffff),14);
                    AutomationProperties.SetName(_listen,name);
                    ToolTipService.SetToolTip(_listen,name);
                }
                ControlAlpha();
            }
        }

        private void ToggleVoice()
        {
            if(_voiceArmed){ManualScroll();return;}
            if(string.IsNullOrWhiteSpace(_text.Text)){_owner.Toast(Ui("请先写下或粘贴讲稿"));return;}
            if(!_owner._microphone){_owner.Toast(Ui("先开启录制麦克风，提词器不会自行开启设备"));return;}
            if(!SpeechReader.Available){_owner.Toast(Ui("请在剪辑台的字幕设置准备本机语音模型"));return;}
            _scroll.Pause();
            _resumeTimed=_resumeMemo=false;
            _resumeVoice=false;
            _startOffset=_readOffset=_cardMode?_script.Offset:_text.SelectionStart;
            _voiceArmed=true;
            SyncSpeech();
            if(!_hearing)_owner.Toast(Ui("录制开始后按语音跟行，再点麦克风恢复手动"));
        }

        internal void RestartReading()
        {
            if (!_voiceArmed && !_cardMode) return;
            StopSpeech();
            _readOffset = _startOffset;
            if(_cardMode){_script.SeekOffset(_startOffset);UpdateCard(false);}
        }

        private void ManualScroll()
        {
            if(!_voiceArmed)return;
            _voiceArmed=false;
            StopSpeech();
            UpdateVoiceButton();
        }

        private void StopSpeech()
        {
            _hearing=false;
            Interlocked.Increment(ref _epoch);
            _speechStop?.Cancel();
            _speechStop=null;
            _readingLine.Visibility=Visibility.Collapsed;
        }

        internal void SyncSpeech()
        {
            if(_shutdown || !IsShowing)return;
            SyncReadingClock();
            if(!_voiceArmed)return;
            if(!_owner._microphone){ManualScroll();return;}
            var session=_owner._session;
            bool active=session is {IsLive:true,Stopping:false} && !_owner._muted && _owner.Phase==RecorderPhase.Live;
            if(active!=_hearing){Interlocked.Increment(ref _epoch);_hearing=active;}
            UpdateVoiceButton();
            if(!active || _speechStop!=null)return;
            _speechStop=new();
            _speechTask=Listen(_speechTask,session!,_speechStop);
        }

        private async Task Listen(Task previous,RecordingSession session,CancellationTokenSource lifetime)
        {
            var ui=DispatcherQueue;
            try
            {
                await previous;
                lifetime.Token.ThrowIfCancellationRequested();
                string text=_text.Text.ReplaceLineEndings("\r");
                bool chinese=text.Take(1200).Any(c=>c is >= '\u3400' and <= '\u9fff');
                int columns=PromptCardLayout.Measure(Draft.Width,Draft.Font,Draft.Lines).Columns;
                var script=_cardMode?_script:await Task.Run(()=>new PrompterScript(text,columns),lifetime.Token);
                lifetime.Token.ThrowIfCancellationRequested();
                script.NewUtterance();
                script.SeekOffset(_readOffset);
                Reveal(script);
                await session.FollowPrompt(chinese,Epoch,phrase=>
                {
                    int revision=Epoch();
                    if(revision<0)return;
                    ui.TryEnqueue(()=>
                    {
                        if(Epoch()!=revision || _speechStop!=lifetime || _shutdown)return;
                        try
                        {
                            int previousLine=script.Index;
                            bool off=script.OffScript;
                            script.Hear(phrase);
                            if(script.Index!=previousLine || off!=script.OffScript)Reveal(script);
                        }
                        catch(Exception){ManualScroll();}
                    });
                },lifetime.Token);
            }
            catch(Exception) when(lifetime.IsCancellationRequested){}
            catch(Exception)
            {
                if(_speechStop!=lifetime || _shutdown)return;
                ManualScroll();
                _owner.Toast(Ui("语音跟行不可用，可以继续手动滚动"));
            }
            finally
            {
                if(_speechStop==lifetime)_speechStop=null;
                lifetime.Dispose();
            }
        }

        private void Reveal(PrompterScript script)
        {
            if(_cardMode){if(ReferenceEquals(script,_script))UpdateCard(true);return;}
            if(script.Count==0 || _view.ViewportHeight<1)return;
            _readOffset=script.Offset;
            var box=_text.GetRectFromCharacterIndex(_readOffset,false);
            if(!double.IsFinite(box.Y) || box.Height<=0)return;
            double top=Math.Clamp(box.Y-_view.ViewportHeight*.28,0,_view.ScrollableHeight);
            _view.ChangeView(null,top,null,true);
            _readingLine.Height=Math.Min(_view.ViewportHeight,box.Height+4);
            _readingLine.Margin=new(10,Math.Max(0,box.Y-top-2),10,0);
            _readingLine.Visibility=Visibility.Visible;
            if(_owner._motion)InterfaceMotion.Cue(_readingLine);
        }
    }
}
