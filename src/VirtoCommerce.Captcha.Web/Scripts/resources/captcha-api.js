angular.module('VirtoCommerce.Captcha')
    .factory('VirtoCommerce.Captcha.webApi', ['$resource', function ($resource) {
        return $resource('api/captcha');
    }]);
