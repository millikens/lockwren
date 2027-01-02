using Avalonia.Controls;

using Lockwren.Services;

internal static partial class Program
{
	private static async Task TextSizeFollows()
	{
		var heading = new TextBlock { Text = "Heading", Classes = { "heading" } };
		var small = new TextBlock { Text = "Small", Classes = { "small" } };
		var plain = new TextBlock { Text = "Plain" };
		var box = new TextBox { Text = "Typed" };
		var icon = new Avalonia.Controls.Shapes.Path { Classes = { "icon" } };
		var w = new Window { Width = 400, Height = 300, ShowActivated = false, Content = new StackPanel { Children = { heading, small, plain, box, icon } } };
		w.Show();
		try
		{
			await Settle();
			Check(heading.FontSize == 18 && small.FontSize == 12 && plain.FontSize == 14 && box.FontSize == 14, $"usual sizes: {heading.FontSize}, {small.FontSize}, {plain.FontSize}, {box.FontSize}");

			TextSize.Apply(2);
			await Settle();
			Check(heading.FontSize == 36 && small.FontSize == 24 && plain.FontSize == 28 && box.FontSize == 28, $"at 200%: {heading.FontSize}, {small.FontSize}, {plain.FontSize}, {box.FontSize}");
			Check(icon.Width == 16, "an icon got larger");

			// No larger than Windows goes, and never smaller
			TextSize.Apply(5);
			Check(TextSize.Factor == TextSize.Largest, "larger than the largest");
			TextSize.Apply(0.5);
			await Settle();
			Check(TextSize.Factor == 1 && plain.FontSize == 14, "smaller than usual");

			// A size chosen in Settings is kept
			AppSettings s = AppSettings.Load();
			s.TextSize = 150;
			s.Save();
			Check(AppSettings.Load().TextSize == 150, "the text size wasn't saved");
			s.TextSize = 0;
			s.Save();
		}
		finally
		{
			TextSize.Apply(1);
			w.Close();
		}
	}
}
