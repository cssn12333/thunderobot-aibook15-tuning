using System;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;

internal sealed partial class PanelWindow {
    static Color Ink=Color.FromArgb(24,38,56),Muted=Color.FromArgb(82,101,119),Blue=Color.FromArgb(22,86,173),
        Green=Color.FromArgb(0,112,102),Pale=Color.FromArgb(239,244,249);
    Label mode,watts,load,caption,detail,sub,mean;
    Button quiet,fast;
    Label TextAt(Control parent,string text,int x,int y,int width,int height,float size,bool bold,Color color){
        Label l=new Label{Text=text,Location=new Point(x,y),Size=new Size(width,height),Font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular),ForeColor=color,TextAlign=ContentAlignment.MiddleLeft};
        parent.Controls.Add(l);return l;
    }
    Button Pick(string title,int x,string command){
        var b=new Button{Text=title,Bounds=new Rectangle(x,273,207,46),FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,Font=new Font("Microsoft YaHei UI",10,FontStyle.Bold)};
        b.FlatAppearance.BorderSize=0;b.Click+=delegate{Dispatch(command);};Controls.Add(b);return b;
    }
    public PanelWindow(){
        AutoScaleDimensions=new SizeF(96f,96f);
        AutoScaleMode=AutoScaleMode.Dpi;
        SuspendLayout();
        ClientSize=new Size(480,397);BackColor=Color.White;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;
        Text="雷神 aibook 15    /    三档调度 v5.1.1";
        ShowIcon=false;
        mode=TextAt(this,"",24,15,432,42,18,true,Ink);
        caption=TextAt(this,"",25,57,440,26,10,false,Muted);
        var box=new Panel{Bounds=new Rectangle(25,95,430,139),BackColor=Pale};
        Controls.Add(box);
        TextAt(box,"CPU 封装功耗",18,11,182,26,9,false,Muted);
        TextAt(box,"CPU 忙碌时间",230,11,182,26,9,false,Muted);
        watts=TextAt(box,"",16,34,200,44,20,true,Ink);
        load=TextAt(box,"",228,34,188,44,20,true,Ink);
        detail=TextAt(box,"",18,78,399,26,9,false,Muted);
        mean=TextAt(box,"",18,104,399,26,9,false,Muted);
        sub=TextAt(this,"",25,238,315,30,9,false,Muted);
        quiet=Pick("日用静音",25,"daily");fast=Pick("主机性能",248,"host");
        TextAt(this,"拔电自动切到续航档，插回电源时沿用上面的选择。",25,327,444,27,9,false,Muted);
        var log=new LinkLabel{Text="能耗记录",Location=new Point(26,362),AutoSize=true,LinkColor=Green,Font=new Font("Microsoft YaHei UI",9)};
        log.LinkClicked+=delegate{using(var win=new History(energy.FileName)){win.ShowDialog(this);}};
        Controls.Add(log);
        var link=new LinkLabel{Text="调度日志",Location=new Point(133,362),AutoSize=true,LinkColor=Blue,Font=new Font("Microsoft YaHei UI",9)};
        link.LinkClicked+=delegate{Process.Start("notepad.exe","\""+System.IO.Path.Combine(Install.Folder,"events.log")+"\"");};
        Controls.Add(link);
        var undo=new LinkLabel{Text="还原并取消自启",Location=new Point(342,362),AutoSize=true,LinkColor=Muted,Font=new Font("Microsoft YaHei UI",9)};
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
        Color accent=policy.Host?Blue:Green;
        mode.Text=thermal.Active?Mode:Mode+" · 仅系统";mode.ForeColor=thermal.Active?accent:Color.FromArgb(168,82,21);
        caption.Text=thermal.Active?Stage+"    /    "+policy.Limit:"风扇与功耗墙暂由系统管理";
        watts.Text=sensor.Watts<0?"采样中":sensor.Watts.ToString("F1")+" W";
        load.Text=sensor.Seconds<0.2?"—":sensor.Busy.ToString("F0")+" %";
        detail.Text=thermal.Detail();
        mean.Text=energy.Describe(policy.DC);
        sub.Text=policy.DC?"下次插电使用":"插电模式";
        quiet.BackColor=Install.Host?Pale:Green;quiet.ForeColor=Install.Host?Ink:Color.White;
        fast.BackColor=Install.Host?Blue:Pale;fast.ForeColor=Install.Host?Color.White:Ink;
    }
}
