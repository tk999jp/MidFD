using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace MidFD.Helpers;

internal sealed class DirectoryHistorySelection
{
    private readonly ComboBox _inputBox;
    private readonly IReadOnlyList<string> _history;
    private string? _lastSetText;
    private int _historyIndex = -1;

    public DirectoryHistorySelection(ComboBox inputBox, IReadOnlyList<string> history)
    {
        _inputBox = inputBox ?? throw new ArgumentNullException(nameof(inputBox));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _lastSetText = inputBox.Text;
    }

    public bool HasCandidates => _history.Count > 0;

    public void SynchronizeIndexFromText()
    {
        _historyIndex = FindIndexFromText(_inputBox.Text);
        _inputBox.SelectedIndex = _historyIndex >= 0 ? _historyIndex : -1;
    }

    public void RecordSelectionChangeCommitted()
    {
        _historyIndex = _inputBox.SelectedIndex;
        _lastSetText = _inputBox.Text;
    }

    public bool MoveSelection(Keys keyCode)
    {
        if (!HasCandidates || (keyCode != Keys.Up && keyCode != Keys.Down))
        {
            return false;
        }

        if (_inputBox.Text != _lastSetText)
        {
            _historyIndex = FindIndexFromText(_inputBox.Text);
        }

        if (keyCode == Keys.Up)
        {
            _historyIndex = _historyIndex < 0
                ? 0
                : Math.Max(_historyIndex - 1, 0);
        }
        else
        {
            _historyIndex = _historyIndex < 0
                ? 0
                : Math.Min(_historyIndex + 1, _history.Count - 1);
        }

        ApplySelection(_historyIndex);
        return true;
    }

    private int FindIndexFromText(string text)
    {
        string trimmedCurrent = text.TrimEnd('\\', '/');
        for (int index = 0; index < _history.Count; index++)
        {
            if (string.Equals(
                    _history[index].TrimEnd('\\', '/'),
                    trimmedCurrent,
                    StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }

    private void ApplySelection(int index)
    {
        if (index < 0 || index >= _history.Count)
        {
            return;
        }

        _historyIndex = index;
        _inputBox.SelectedIndex = index;
        _inputBox.Text = _history[index];
        _lastSetText = _inputBox.Text;
        _inputBox.SelectAll();
    }
}
