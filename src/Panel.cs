using System;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;

internal sealed partial class PanelWindow {
    static Color Ink=Color.FromArgb(24,38,56),Muted=Color.FromArgb(82,101,119),Blue=Color.FromArgb(22,86,173),
        Green=Color.FromArgb(0,112,102),Purple=Color.FromArgb(104,65,164),Pale=Color.FromArgb(239,244,249);
    Label mode,watts,load,caption,detail,sub,mean,sensors;
    Button quiet,game,fast;
    Label TextAt(Control parent,string text,int x,int y,int width,int height,float size,bool bold,Color color){
        Label l=new Label{Text=text,Location=new Point(x,y),Size=new Size(width,height),Font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular),ForeColor=color,TextAlign=ContentAlignment.MiddleLeft};
        parent.Controls.Add(l);return l;
    }
    Button Pick(string title,int x,string command){
        var b=new Button{Text=title,Bounds=new Rectangle(x,299,136,46),FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,Font=new Font("Microsoft YaHei UI",10,FontStyle.Bold)};
        b.FlatAppearance.BorderSize=0;b.Click+=delegate{Dispatch(command);};Controls.Add(b);return b;
    }
    public PanelWindow(){
        AutoScaleDimensions=new SizeF(96f,96f);
        AutoScaleMode=AutoScaleMode.Dpi;
        SuspendLayout();
        ClientSize=new Size(480,423);BackColor=Color.White;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;
        Text="雷神 aibook 15    /    四档调度 v6.1.1";
        ShowIcon=false;
        mode=TextAt(this,"",24,15,432,42,18,true,Ink);
        caption=TextAt(this,"",25,57,440,26,10,false,Muted);
        var box=new Panel{Bounds=new Rectangle(25,95,430,165),BackColor=Pale};
        Controls.Add(box);
        TextAt(box,"CPU 封装功耗",18,11,182,26,9,false,Muted);
        TextAt(box,"CPU 忙碌时间",230,11,182,26,9,false,Muted);
        watts=TextAt(box,"",16,34,200,44,20,true,Ink);
        load=TextAt(box,"",228,34,188,44,20,true,Ink);
        detail=TextAt(box,"",18,78,399,26,9,false,Muted);
        sensors=TextAt(box,"",18,104,399,26,9,false,Muted);
        mean=TextAt(box,"",18,130,399,26,9,false,Muted);
        sub=TextAt(this,"",25,264,430,30,9,false,Muted);
        quiet=Pick(AcChoice.Label("daily"),25,"daily");
        game=Pick(AcChoice.Label("game"),172,"game");
        fast=Pick(AcChoice.Label("host"),319,"host");
        TextAt(this,"拔电自动切到续航档，插回电源时沿用上面的选择。",25,353,444,27,9,false,Muted);
        var log=new LinkLabel{Text="能耗记录",Location=new Point(26,388),AutoSize=true,LinkColor=Green,Font=new Font("Microsoft YaHei UI",9)};
        log.LinkClicked+=delegate{using(var win=new History(energy.FileName)){win.ShowDialog(this);}};
        Controls.Add(log);
        var link=new LinkLabel{Text="调度日志",Location=new Point(133,388),AutoSize=true,LinkColor=Blue,Font=new Font("Microsoft YaHei UI",9)};
        link.LinkClicked+=delegate{Process.Start("notepad.exe","\""+System.IO.Path.Combine(Install.Folder,"events.log")+"\"");};
        Controls.Add(link);
        var undo=new LinkLabel{Text="还原并取消自启",Location=new Point(342,388),AutoSize=true,LinkColor=Muted,Font=new Font("Microsoft YaHei UI",9)};
        undo.LinkClicked+=delegate{ConfirmRestore();};
        Controls.Add(undo);
        FormClosing+=delegate(object s,FormClosingEventArgs e){
            if(!closed && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}
        };
        ResumeLayout(true);
    }
    void ConfirmRestore(){
        if(MessageBox.Show("恢复风扇表、功耗墙和电源方案并移除登录启动？删除驱动登录任务时需管理员授权。","雷神调度",MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes)Dispatch("restore");
    }
    void Reveal(){
        DrawPanel();Show();WindowState=FormWindowState.Normal;Activate();
    }
    string Stage {get{return thermal.Assisting?"交互加速":policy.Label;}}
    void RefreshView(){
        if(Visible)DrawPanel();
    }
    // The window opens only on an explicit status request.
    void DrawPanel(){
        Color accent=policy.Game?Purple:policy.Host?Blue:Green;
        mode.Text=thermal.Active?Mode:Mode+" · 仅系统";mode.ForeColor=thermal.Active?accent:Color.FromArgb(168,82,21);
        string note=thermal.LimitNote;
        caption.Text=thermal.Active?(note.Length>0?note:Stage+"    /    "+policy.Limit):"风扇与功耗墙暂由系统管理";
        caption.ForeColor=note.Length>0?Color.FromArgb(155,69,14):Muted;
        sensors.Text=thermal.Sensors;
        watts.Text=sensor.Watts<0?"采样中":sensor.Watts.ToString("F1")+" W";
        load.Text=sensor.Seconds<0.2?"—":sensor.Busy.ToString("F0")+" %";
        detail.Text=thermal.Detail();
        mean.Text=energy.Describe(policy.DC);
        sub.Text=policy.DC?"下次插电使用"+AcChoice.Label(Install.Preference):"插电模式";
        Highlight(quiet,Install.Preference=="daily",Green);
        Highlight(game,Install.Preference=="game",Purple);
        Highlight(fast,Install.Preference=="host",Blue);
    }
    static void Highlight(Button button,bool selected,Color color){
        button.BackColor=selected?color:Pale;
        button.ForeColor=selected?Color.White:Ink;
    }
}
