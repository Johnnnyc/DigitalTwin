/**
 * Simplified OrbitControls for Three.js r128
 */
THREE.OrbitControls = function(object, domElement) {
    this.object = object;
    this.domElement = domElement;
    this.enabled = true;
    this.enableDamping = false;
    this.dampingFactor = 0.05;
    this.enableZoom = true;
    this.enableRotate = true;
    this.enablePan = true;
    this.minDistance = 0;
    this.maxDistance = Infinity;
    this.minPolarAngle = 0;
    this.maxPolarAngle = Math.PI;
    this.minAzimuthAngle = -Infinity;
    this.maxAzimuthAngle = Infinity;
    this.target = new THREE.Vector3();

    var scope = this;
    var STATE = { NONE: -1, ROTATE: 0, ZOOM: 1, PAN: 2 };
    var state = STATE.NONE;
    var spherical = new THREE.Spherical();
    var sphericalDelta = new THREE.Spherical();
    var scale = 1;
    var panOffset = new THREE.Vector3();
    var rotateStart = new THREE.Vector2();
    var rotateEnd = new THREE.Vector2();
    var rotateDelta = new THREE.Vector2();
    var panStart = new THREE.Vector2();
    var panEnd = new THREE.Vector2();
    var panDelta = new THREE.Vector2();

    var offset = new THREE.Vector3();
    var quat = new THREE.Quaternion().setFromUnitVectors(object.up, new THREE.Vector3(0, 1, 0));
    var quatInverse = quat.clone().invert();

    this.update = function() {
        var position = scope.object.position;
        offset.copy(position).sub(scope.target);
        offset.applyQuaternion(quat);
        spherical.setFromVector3(offset);

        if (scope.enableDamping) {
            spherical.theta += sphericalDelta.theta * scope.dampingFactor;
            spherical.phi += sphericalDelta.phi * scope.dampingFactor;
        } else {
            spherical.theta += sphericalDelta.theta;
            spherical.phi += sphericalDelta.phi;
        }

        spherical.phi = Math.max(scope.minPolarAngle, Math.min(scope.maxPolarAngle, spherical.phi));
        spherical.makeSafe();
        spherical.radius *= scale;
        spherical.radius = Math.max(scope.minDistance, Math.min(scope.maxDistance, spherical.radius));

        if (scope.enableDamping) {
            scope.target.addScaledVector(panOffset, scope.dampingFactor);
        } else {
            scope.target.add(panOffset);
        }

        offset.setFromSpherical(spherical);
        offset.applyQuaternion(quatInverse);
        position.copy(scope.target).add(offset);
        scope.object.lookAt(scope.target);

        if (scope.enableDamping) {
            sphericalDelta.theta *= (1 - scope.dampingFactor);
            sphericalDelta.phi *= (1 - scope.dampingFactor);
            panOffset.multiplyScalar(1 - scope.dampingFactor);
        } else {
            sphericalDelta.set(0, 0, 0);
            panOffset.set(0, 0, 0);
        }

        scale = 1;
        return false;
    };

    function rotateLeft(angle) {
        sphericalDelta.theta -= angle;
    }

    function rotateUp(angle) {
        sphericalDelta.phi -= angle;
    }

    function panLeft(distance, objectMatrix) {
        var v = new THREE.Vector3();
        v.setFromMatrixColumn(objectMatrix, 0);
        v.multiplyScalar(-distance);
        panOffset.add(v);
    }

    function panUp(distance, objectMatrix) {
        var v = new THREE.Vector3();
        v.setFromMatrixColumn(objectMatrix, 1);
        v.multiplyScalar(distance);
        panOffset.add(v);
    }

    function pan(deltaX, deltaY) {
        var element = scope.domElement;
        var position = scope.object.position;
        var tOffset = position.clone().sub(scope.target);
        var targetDistance = tOffset.length();
        targetDistance *= Math.tan((scope.object.fov / 2) * Math.PI / 180.0);
        panLeft(2 * deltaX * targetDistance / element.clientHeight, scope.object.matrix);
        panUp(2 * deltaY * targetDistance / element.clientHeight, scope.object.matrix);
    }

    function zoomIn(zoomScale) {
        scale /= zoomScale;
    }

    function zoomOut(zoomScale) {
        scale *= zoomScale;
    }

    function onMouseDown(event) {
        if (!scope.enabled) return;
        event.preventDefault();
        if (event.button === 0) {
            if (!scope.enableRotate) return;
            rotateStart.set(event.clientX, event.clientY);
            state = STATE.ROTATE;
        } else if (event.button === 1) {
            if (!scope.enableZoom) return;
            state = STATE.ZOOM;
        } else if (event.button === 2) {
            if (!scope.enablePan) return;
            panStart.set(event.clientX, event.clientY);
            state = STATE.PAN;
        }
        if (state !== STATE.NONE) {
            document.addEventListener('mousemove', onMouseMove, false);
            document.addEventListener('mouseup', onMouseUp, false);
        }
    }

    function onMouseMove(event) {
        if (!scope.enabled) return;
        event.preventDefault();
        if (state === STATE.ROTATE) {
            rotateEnd.set(event.clientX, event.clientY);
            rotateDelta.subVectors(rotateEnd, rotateStart).multiplyScalar(0.005);
            rotateLeft(2 * Math.PI * rotateDelta.x);
            rotateUp(2 * Math.PI * rotateDelta.y);
            rotateStart.copy(rotateEnd);
        } else if (state === STATE.PAN) {
            panEnd.set(event.clientX, event.clientY);
            panDelta.subVectors(panEnd, panStart).multiplyScalar(1);
            pan(panDelta.x, panDelta.y);
            panStart.copy(panEnd);
        }
    }

    function onMouseUp() {
        document.removeEventListener('mousemove', onMouseMove, false);
        document.removeEventListener('mouseup', onMouseUp, false);
        state = STATE.NONE;
    }

    function onMouseWheel(event) {
        if (!scope.enabled || !scope.enableZoom) return;
        event.preventDefault();
        event.stopPropagation();
        if (event.deltaY < 0) {
            zoomIn(0.95);
        } else if (event.deltaY > 0) {
            zoomOut(1.05);
        }
    }

    function onContextMenu(event) {
        if (!scope.enabled) return;
        event.preventDefault();
    }

    this.dispose = function() {
        scope.domElement.removeEventListener('contextmenu', onContextMenu, false);
        scope.domElement.removeEventListener('mousedown', onMouseDown, false);
        scope.domElement.removeEventListener('wheel', onMouseWheel, false);
        document.removeEventListener('mousemove', onMouseMove, false);
        document.removeEventListener('mouseup', onMouseUp, false);
    };

    this.reset = function() {
        scope.target.copy(scope.target0 || new THREE.Vector3());
        scope.object.position.copy(scope.position0 || new THREE.Vector3(0, 0, 5));
        scope.object.lookAt(scope.target);
        sphericalDelta.set(0, 0, 0);
        panOffset.set(0, 0, 0);
        scale = 1;
        scope.update();
    };

    scope.domElement.addEventListener('contextmenu', onContextMenu, false);
    scope.domElement.addEventListener('mousedown', onMouseDown, false);
    scope.domElement.addEventListener('wheel', onMouseWheel, { passive: false });

    this.update();
};