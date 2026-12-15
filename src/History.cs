using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Globalization;

// Create the history window on demand. The background loop keeps no table or application history.
internal sealed class History : Form {
    ListView list=new ListView();
    Label info=new Label();
    string path;
    static string Value(string s,string format){
        double v;return Double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out v)?v.ToString(format):"—";
    }
    public History(string file){
        path=file;
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        SuspendLayout();
        Font=new Font("Microsoft YaHei UI",9);
        BackColor=Color.White;ForeColor=Color.FromArgb(24,38,56);
        StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(845,455);
        Text="能耗记录   /   雷神 aibook 15";
        var title=new Label{Text="最近的能耗记录",Font=new Font("Microsoft YaHei UI",15,FontStyle.Bold),
           Bounds=new Rectangle(18,12,430,36),ForeColor=Color.FromArgb(0,112,102)};
        var reload=new Button{Text="刷新",Bounds=new Rectangle(738,15,86,30),Anchor=AnchorStyles.Top|AnchorStyles.Right};
        reload.Click+=delegate{ReadRows();};
        info.Bounds=new Rectangle(20,54,806,42);info.ForeColor=Color.FromArgb(82,101,119);
        info.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        list.View=View.Details;list.FullRowSelect=true;list.MultiSelect=false;
        list.Bounds=new Rectangle(20,103,805,303);list.BorderStyle=BorderStyle.FixedSingle;
        list.Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
        string[] labels={"结束时间","档位","时长 s","封装 W","电池 W","用电 mWh","CPU %","轻载 s","风扇 RPM"};
        int[] widths={111,62,63,74,74,90,67,74,146};
        for(int i=0;i<labels.Length;i++)list.Columns.Add(labels[i],widths[i],i<2?HorizontalAlignment.Left:HorizontalAlignment.Right);
        var legend=new Label{Text="电池 W 是电池报告的平均放电功率。用电 mWh 取容量差。插电或数据缺失时显示 —。",
            Bounds=new Rectangle(20,419,808,28),ForeColor=info.ForeColor,
            Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Bottom};
        Controls.AddRange(new Control[]{title,reload,info,list,legend});
        ResumeLayout(true);
        MinimumSize=new Size(650,350);
        ReadRows();
    }
    void ReadRows(){
        list.BeginUpdate();list.Items.Clear();
        try{
            string[] rows=File.Exists(path)?File.ReadAllLines(path):new string[0];
            for(int i=rows.Length-1;i>0&&list.Items.Count<144;i--){
                string[] v=rows[i].Split(',');
                if(v.Length!=11||v[0].Length!=19)continue;
                string profile=v[1]=="battery"?"续航":v[1]=="host"?"主机":"日用";
                var line=new ListViewItem(new string[]{v[0].Substring(5,11),profile,Value(v[2],"F0"),Value(v[3],"F1"),
                    Value(v[5],"F1"),Value(v[6],"F0"),Value(v[4],"F1"),Value(v[9],"F0"),
                    Value(v[7],"F0")+" / "+Value(v[8],"F0")});
                if(list.Items.Count%2==1)line.BackColor=Color.FromArgb(242,247,249);
                list.Items.Add(line);
            }
            info.Text=new RecentUse(rows).ToString()+
                "\r\n按时间从新到旧排列。每行约 5 分钟，上方汇总最近连续同档的至多 6 条。封装功耗不等于整机耗电。";
        }catch(IOException){info.Text="暂时无法读取能耗文件，请稍后刷新。";}
        catch(UnauthorizedAccessException){info.Text="当前账户无法读取能耗文件。";}
        finally{list.EndUpdate();}
    }
}
