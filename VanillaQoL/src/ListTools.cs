using Noesis;
using System;

namespace VanillaQoL
{
    internal static class ListTools
    {
        internal static StackPanel Add(ListView list)
        {
            if(!(list.Parent is Grid grid)) return null;
            var margin=list.Margin;
            var bar=new StackPanel { Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Bottom,
                HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(margin.Left,0,margin.Right,margin.Bottom) };
            Grid.SetRow(bar,Grid.GetRow(list));
            Grid.SetColumn(bar,Grid.GetColumn(list));
            Grid.SetRowSpan(bar,Grid.GetRowSpan(list));
            Grid.SetColumnSpan(bar,Grid.GetColumnSpan(list));
            list.Margin=new Thickness(margin.Left,margin.Top,margin.Right,margin.Bottom+30);
            grid.Children.Add(bar);
            list.IsVisibleChanged+=(s,e)=>bar.Visibility=list.IsVisible?Visibility.Visible:Visibility.Collapsed;
            bar.Visibility=list.IsVisible?Visibility.Visible:Visibility.Collapsed;
            return bar;
        }
        internal static Button Action(StackPanel bar,string text,Action action)
        {
            var b=new Button{Content=text,Height=27,FontSize=14,Margin=new Thickness(2,0,2,0)};
            b.Click+=(s,e)=>{ e.Handled=true; try { action(); } catch(Exception ex){Plugin.Log.LogError(ex);} };
            bar.Children.Add(b);
            return b;
        }
    }
}
