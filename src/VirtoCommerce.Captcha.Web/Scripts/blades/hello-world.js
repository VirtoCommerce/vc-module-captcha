angular.module('VirtoCommerce.Captcha')
    .controller('VirtoCommerce.Captcha.helloWorldController', ['$scope', 'VirtoCommerce.Captcha.webApi', function ($scope, api) {
        var blade = $scope.blade;
        blade.title = 'Captcha';

        blade.refresh = function () {
            api.get(function (data) {
                blade.title = 'captcha.blades.hello-world.title';
                blade.data = data.result;
                blade.isLoading = false;
            });
        };

        blade.refresh();
    }]);
