using Windows.UI.Xaml.Controls;

namespace Rocka.Ui
{
    /// <summary>
    /// A message in a conversation, shared by every app that talks (docs/ecossistema.md 2.1). Its DataContext is the app's own message
    /// model, read by these names: Gap, Side, Fill, Corners, Ink, Faint, QuoteFill, TextSize; DayVisibility/DayText (a day line instead of
    /// a bubble); BubbleVisibility; Sender/SenderBrush/SenderVisibility; QuoteWho/QuoteText/QuoteVisibility; Image/ImageVisibility;
    /// FileGlyph/FileLine/FileVisibility; Note/NoteVisibility; Text/TextVisibility; Reactions/ReactionsVisibility; Time; Ticks/TicksBrush.
    /// Image and Note may change after the row is shown (the model raises PropertyChanged for them).
    /// </summary>
    public sealed partial class MessageBubble : UserControl
    {
        public MessageBubble() { this.InitializeComponent(); }
    }
}
