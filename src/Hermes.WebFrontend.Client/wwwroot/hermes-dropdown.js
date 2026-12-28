window.hermesDropdown = {
  initClickOutside: function () {
    if (window._hermesDropdownInitialized) {
      return;
    }
    window._hermesDropdownInitialized = true;

    function closeOthers(event) {
      document.querySelectorAll('details.news-ms[open]').forEach(function (details) {
        if (!details.contains(event.target)) {
          details.removeAttribute('open');
        }
      });
    }

    // With "focusin", an open dropdown also does not hide the next field when the focus moves there.
    document.addEventListener('pointerdown', closeOthers);
    document.addEventListener('focusin', closeOthers);

    document.addEventListener('keydown', function (event) {
      // Enter in a dropdown must not send the form around it.
      if (event.key === 'Enter' && event.target.matches('details.news-ms input')) {
        event.preventDefault();
      }

      if (event.key === 'Escape') {
        var openDetails = document.querySelectorAll('details.news-ms[open]');
        openDetails.forEach(function (details) {
          details.removeAttribute('open');
        });
      }
    });
  }
};
