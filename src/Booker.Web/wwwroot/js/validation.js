// Client-side adapters for Booker's custom validation attributes.
(function ($) {
  'use strict';
  if (!$ || !$.validator || !$.validator.unobtrusive) {
    return;
  }

  // MustBeTrueAttribute: a checkbox that has to be ticked (for example accepting the terms).
  $.validator.addMethod('mustbetrue', function (value, element) {
    return element.checked === true;
  });
  $.validator.unobtrusive.adapters.addBool('mustbetrue');
})(window.jQuery);
