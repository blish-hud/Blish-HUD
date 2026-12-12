using System;
using System.Collections.Generic;
using System.Linq;
using Blish_HUD.Controls;
using Blish_HUD.Graphics.UI;
using Blish_HUD.Settings.UI.Presenters;
using Microsoft.Xna.Framework;

namespace Blish_HUD.Settings.UI.Views {

    /// <summary>
    /// Typically used with a <see cref="Presenters.SettingsMenuPresenter"/> to create
    /// a settings tab view where menu items can be registered.
    /// </summary>
    public class SettingsMenuView : View {

        public event EventHandler<ControlActivatedEventArgs> MenuItemSelected;

        private Menu          _menuSettingsList;
        private ViewContainer _settingViewContainer;

        public SettingsMenuView() { /* NOOP */ }

        public SettingsMenuView(ISettingsMenuRegistrar settingsMenuRegistrar) {
            this.WithPresenter(new SettingsMenuPresenter(this, settingsMenuRegistrar));
        }

        protected override void Build(Container buildPanel) {
            var settingsMenuSection = new Panel() {
                ShowBorder = true,
                Size       = new Point(265, 680),
                Location   = new Point(9,   10),
                Title      = Strings.GameServices.SettingsService.SettingsTab,
                Parent     = buildPanel,
                CanScroll  = true,
            };

            _menuSettingsList = new Menu() {
                Size           = settingsMenuSection.ContentRegion.Size,
                MenuItemHeight = 40,
                Parent         = settingsMenuSection,
                CanSelect      = true,
            };

            _menuSettingsList.ItemSelected += SettingsListMenuOnItemSelected;

            _settingViewContainer = new ViewContainer() {
                FadeView = true,
                Size     = new Point(718,                    settingsMenuSection.Height),
                Location = new Point(buildPanel.Width - 740, 10),
                Parent   = buildPanel
            };
        }

        public void SetSettingView(IView view) {
            _settingViewContainer.Show(view);
        }

        public void SetMenuItems(IEnumerable<MenuItem> menuItems) {
            if (_menuSettingsList == null) return;

            var menuItemsList       = menuItems.ToList();
            var selectedMenuItem    = _menuSettingsList.SelectedMenuItem;

            _menuSettingsList.ClearChildren();

            foreach (var menuItem in menuItemsList) {
                menuItem.Parent = _menuSettingsList;
            }

            var itemToSelect = selectedMenuItem != null && menuItemsList.Contains(selectedMenuItem)
                                   ? selectedMenuItem
                                   : _menuSettingsList.FirstOrDefault() as MenuItem;

            if (itemToSelect == null || _menuSettingsList.SelectedMenuItem == itemToSelect) return;

            // MenuItem.Selected persists when menu items are reused by a new SettingsMenuView.
            // Clear that stale state so Select() fires ItemSelected and builds the view again.
            itemToSelect.Deselect();
            _menuSettingsList.Select(itemToSelect);
        }

        private void SettingsListMenuOnItemSelected(object sender, ControlActivatedEventArgs e) {
            this.MenuItemSelected?.Invoke(this, e);
        }

        protected override void Unload() {
            base.Unload();
            
            if (_menuSettingsList != null) {
                _menuSettingsList.ItemSelected -= SettingsListMenuOnItemSelected;
            }
        }

    }
}
