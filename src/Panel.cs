using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Diagnostics;

internal sealed partial class PanelWindow {
    static Color Ink=Color.FromArgb(24,38,56),Muted=Color.FromArgb(82,101,119),Blue=Color.FromArgb(22,86,173),
        Green=Color.FromArgb(0,112,102),Pale=Color.FromArgb(239,244,249);
    Label mode,watts,load,caption,detail,sub;
    Button quiet,fast;
    ToolStripMenuItem dayItem,hostItem;
    Icon greenIcon,blueIcon;
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr h);
    Icon Badge(Color color){
        using(var b=new Bitmap(40,40))using(var g=Graphics.FromImage(b))using(var brush=new SolidBrush(color)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.FillEllipse(brush,0,0,40,40);
            using(var pen=new Pen(Color.White,3.5f)){
                g.DrawArc(pen,7,8,26,26,145,250);
                g.DrawLine(pen,20,22,28,14);
            }
            g.FillEllipse(Brushes.White,16,18,8,8);
            IntPtr h=b.GetHicon();
            try{using(Icon icon=Icon.FromHandle(h))return (Icon)icon.Clone();}finally{DestroyIcon(h);}
        }
    }
    Label TextAt(Control parent,string text,int x,int y,int width,int height,float size,bool bold,Color color){
        Label l=new Label{Text=text,Location=new Point(x,y),Size=new Size(width,height),Font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular),ForeColor=color,TextAlign=ContentAlignment.MiddleLeft};
        parent.Controls.Add(l);return l;
    }
    Button Pick(string title,int x,string command){
        var b=new Button{Text=title,Bounds=new Rectangle(x,245,207,46),FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,Font=new Font("Microsoft YaHei UI",10,FontStyle.Bold)};
        b.FlatAppearance.BorderSize=0;b.Click+=delegate{Dispatch(command);};Controls.Add(b);return b;
    }
    public PanelWindow(){
        AutoScaleDimensions=new SizeF(96f,96f);
        AutoScaleMode=AutoScaleMode.Dpi;
        SuspendLayout();
        ClientSize=new Size(480,368);BackColor=Color.White;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;
        Text="雷神 aibook 15    /    三档调度";
        greenIcon=Badge(Green);blueIcon=Badge(Blue);
        mode=TextAt(this,"",24,15,218,42,18,true,Ink);
        caption=TextAt(this,"",25,57,440,26,10,false,Muted);
        var box=new Panel{Bounds=new Rectangle(25,95,430,111),BackColor=Pale};
        Controls.Add(box);
        TextAt(box,"CPU 封装功耗",18,11,182,26,9,false,Muted);
        TextAt(box,"CPU 忙碌时间",230,11,182,26,9,false,Muted);
        watts=TextAt(box,"",16,34,200,44,20,true,Ink);
        load=TextAt(box,"",228,34,188,44,20,true,Ink);
        detail=TextAt(box,"",18,78,399,26,9,false,Muted);
        sub=TextAt(this,"",25,210,315,30,9,false,Muted);
        quiet=Pick("日用静音",25,"daily");fast=Pick("主机性能",248,"host");
        TextAt(this,"拔电自动切到续航档，插回电源时沿用上面的选择。",25,299,444,27,9,false,Muted);
        var link=new LinkLabel{Text="打开调度日志",Location=new Point(26,334),AutoSize=true,LinkColor=Blue,Font=new Font("Microsoft YaHei UI",9)};
        link.LinkClicked+=delegate{Process.Start("notepad.exe","\""+System.IO.Path.Combine(Install.Folder,"events.log")+"\"");};
        Controls.Add(link);
        var undo=new LinkLabel{Text="还原并取消自启",Location=new Point(342,334),AutoSize=true,LinkColor=Muted,Font=new Font("Microsoft YaHei UI",9)};
        undo.LinkClicked+=delegate{ConfirmRestore();};
        Controls.Add(undo);
        var menu=new ContextMenuStrip();
        menu.Items.Add("查看实时状态",null,delegate{Reveal();});
        menu.Items.Add(new ToolStripSeparator());
        dayItem=(ToolStripMenuItem)menu.Items.Add("插电  ·  日用静音",null,delegate{Dispatch("daily");});
        hostItem=(ToolStripMenuItem)menu.Items.Add("插电  ·  主机性能",null,delegate{Dispatch("host");});
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("还原并取消登录启动",null,delegate{
            ConfirmRestore();
        });
        tray.ContextMenuStrip=menu;
        tray.MouseClick+=delegate(object s,MouseEventArgs e){if(e.Button==MouseButtons.Left)Reveal();};
        FormClosing+=delegate(object s,FormClosingEventArgs e){
            if(!closed && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}
        };
        ResumeLayout(true);
    }
    void ConfirmRestore(){
        if(MessageBox.Show("恢复风扇表、功耗墙和电源方案并移除登录启动？删除驱动登录任务时需管理员授权。","雷神调度",MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes)Dispatch("restore");
    }
    void Reveal(){
        RefreshView();Show();WindowState=FormWindowState.Normal;Activate();
    }
    void RefreshView(){
        Color accent=policy.Host?Blue:Green;
        mode.Text=Mode;mode.ForeColor=accent;
        string state=policy.Hot?"局部控温":(policy.Index>0||policy.Wide)?"持续负载":"按需响应";
        caption.Text=state+"    /    "+policy.Limit;
        watts.Text=sensor.Watts<0?"采样中":sensor.Watts.ToString("F1")+" W";
        load.Text=sensor.Seconds<0.2?"—":sensor.Busy.ToString("F0")+" %";
        detail.Text=thermal.Detail();
        sub.Text=policy.DC?"下次插电使用":"插电模式";
        dayItem.Checked=!Install.Host;hostItem.Checked=Install.Host;
        quiet.BackColor=Install.Host?Pale:Green;quiet.ForeColor=Install.Host?Ink:Color.White;
        fast.BackColor=Install.Host?Blue:Pale;fast.ForeColor=Install.Host?Color.White:Ink;
        Icon badge=policy.Host?blueIcon:greenIcon;if(tray.Icon!=badge){Icon=badge;tray.Icon=badge;}
        string tip="雷神  ·  "+Mode+"  ·  "+state;if(tray.Text!=tip)tray.Text=tip;
    }
}
