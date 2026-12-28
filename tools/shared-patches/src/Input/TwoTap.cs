namespace DualSouls.Controllers
{
    /// <summary>
    /// "Tap to select, tap again to confirm" for the inventory of both games.
    ///
    /// The game or the pad may have selected an item already, and a finger can land beside the item it
    /// lifts from, or stay down while the page turns. None of that is a second tap. So a tap counts only
    /// when it is pressed and released on the same item of the same page, and it confirms only when the
    /// tap before it was on that item too and the game's cursor has been there ever since.
    ///
    /// Pages and items are whatever tells them apart: Unity objects or names.
    /// </summary>
    public sealed class TwoTap
    {
        public enum Result { None, Select, Confirm }

        object _downPage, _downItem;
        object _page, _item;
        bool _there;

        /// <summary>Whether a first tap waits for its second, so that the owner has to call <see cref="Observe"/>.</summary>
        public bool Waiting { get { return _item != null; } }

        public void Press(object page, object item)
        {
            _downPage = page;
            _downItem = item;
        }

        /// <param name="selected">What the game has selected now.</param>
        public Result Release(object page, object item, object selected)
        {
            object downPage = _downPage, downItem = _downItem;
            _downPage = _downItem = null;
            if (page == null || item == null || !item.Equals(downItem) || !page.Equals(downPage))
            {
                Clear();
                return Result.None;
            }
            Observe(page, selected);
            if (_there && item.Equals(_item)) return Result.Confirm;
            _page = page;
            _item = item;
            _there = item.Equals(selected);
            return Result.Select;
        }

        /// <summary>Every frame while a tap waits: the game's cursor may still be on its way to the item, but not leave it.</summary>
        public void Observe(object page, object selected)
        {
            if (_item == null) return;
            if (!_page.Equals(page)) Clear();
            else if (_item.Equals(selected)) _there = true;
            else if (_there) Clear();
        }

        /// <summary>A drag, a cancelled touch, another page, the inventory closed.</summary>
        public void Clear()
        {
            _downPage = _downItem = _page = _item = null;
            _there = false;
        }
    }
}
