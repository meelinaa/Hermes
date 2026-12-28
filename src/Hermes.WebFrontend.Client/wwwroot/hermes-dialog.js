// Only scripts can open native dialogs in a way that blocks the page behind them. The browser then keeps the focus inside,
// closes them with Escape, and returns the focus afterwards.
window.hermesDialog = {
  open(dialog) {
    if (!dialog.open) {
      dialog.showModal();
    }
  },

  close(dialog) {
    dialog.close();
  },

  isOpen(dialog) {
    return dialog.open;
  },
};
