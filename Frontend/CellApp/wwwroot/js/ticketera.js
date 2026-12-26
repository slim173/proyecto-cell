// Impresión directa en la ticketera (ESC/POS) por USB (WebUSB) o por puerto serie / COM (Web Serial).
// Solo Chrome y Edge, y en una dirección segura (https o localhost).
// El navegador recuerda la impresora elegida: la primera vez se pide permiso con un botón.
(function () {
    const CLAVE_MODO = 'ticketera_modo';        // 'usb' | 'serie'
    const CLAVE_BAUDIOS = 'ticketera_baudios';  // 9600 por defecto
    let pendiente = null;                       // { bytes, ref } a la espera de conectar

    function aBytes(base64) {
        const bin = atob(base64);
        const b = new Uint8Array(bin.length);
        for (let i = 0; i < bin.length; i++) b[i] = bin.charCodeAt(i);
        return b;
    }

    function puntoUsb(dev) {
        for (const i of dev.configuration.interfaces)
            for (const alt of i.alternates) {
                const e = alt.endpoints.find(x => x.direction === 'out' && x.type === 'bulk');
                if (e) return { iface: i, ep: e };
            }
        return null;
    }

    async function enviarUsb(dev, bytes) {
        if (!dev.opened) await dev.open();
        if (dev.configuration === null) await dev.selectConfiguration(1);
        const p = puntoUsb(dev);
        if (!p) throw new Error('sin_salida');
        if (!p.iface.claimed) {
            try { await dev.claimInterface(p.iface.interfaceNumber); }
            catch (e) { throw new Error('ocupada'); }   // en Windows el driver de la impresora no la suelta
        }
        for (let i = 0; i < bytes.length; i += 4096)
            await dev.transferOut(p.ep.endpointNumber, bytes.slice(i, i + 4096));
    }

    async function enviarSerie(port, bytes) {
        const baudios = parseInt(localStorage.getItem(CLAVE_BAUDIOS) || '9600', 10);
        if (!port.writable) await port.open({ baudRate: baudios });
        const w = port.writable.getWriter();
        try { await w.write(bytes); } finally { w.releaseLock(); }
    }

    async function conocida() {
        const modo = localStorage.getItem(CLAVE_MODO);
        if (modo === 'usb' && navigator.usb) {
            const d = await navigator.usb.getDevices();
            if (d.length) return { modo, disp: d[0] };
        }
        if (modo === 'serie' && navigator.serial) {
            const p = await navigator.serial.getPorts();
            if (p.length) return { modo, disp: p[0] };
        }
        return null;
    }

    async function enviar(modo, disp, bytes) {
        if (modo === 'usb') await enviarUsb(disp, bytes);
        else await enviarSerie(disp, bytes);
    }

    function error(e) {
        const m = (e && e.message) || String(e);
        if (m === 'ocupada') return 'ocupada';
        if (m === 'sin_salida') return 'sin_salida';
        if (e && e.name === 'NotFoundError') return 'cancelado';
        if (e && e.name === 'SecurityError') return 'permiso';
        return m;
    }

    window.cellTicketera = {
        /** Qué admite este navegador: 'usb', 'serie' o los dos ('' si ninguno). */
        soporte() {
            return [navigator.usb ? 'usb' : '', navigator.serial ? 'serie' : ''].filter(x => x).join(',');
        },

        /** Imprime en la ticketera ya conectada. Devuelve 'ok', 'conectar' (falta elegirla) o un error. */
        async imprimir(base64, ref) {
            const bytes = aBytes(base64);
            pendiente = { bytes, ref };
            try {
                const c = await conocida();
                if (!c) return 'conectar';
                await enviar(c.modo, c.disp, bytes);
                pendiente = null;
                return 'ok';
            } catch (e) { return error(e); }
        },

        /** Pide la impresora (desde el clic del botón, que es lo que exige el navegador) e imprime lo pendiente. */
        async conectar(modo) {
            const p = pendiente;
            let r;
            try {
                let disp;
                if (modo === 'usb') disp = await navigator.usb.requestDevice({ filters: [] });
                else disp = await navigator.serial.requestPort();
                localStorage.setItem(CLAVE_MODO, modo);
                if (p) { await enviar(modo, disp, p.bytes); pendiente = null; }
                r = 'ok';
            } catch (e) { r = error(e); }
            if (p && p.ref) await p.ref.invokeMethodAsync('Resultado', r);
            return r;
        },

        /** Olvida la impresora elegida (para cambiar de impresora o de conexión). */
        async olvidar() {
            localStorage.removeItem(CLAVE_MODO);
            try { for (const d of (navigator.usb ? await navigator.usb.getDevices() : [])) await d.forget?.(); } catch { }
            try { for (const p of (navigator.serial ? await navigator.serial.getPorts() : [])) await p.forget?.(); } catch { }
        },

        baudios(v) { if (v) localStorage.setItem(CLAVE_BAUDIOS, String(v)); return localStorage.getItem(CLAVE_BAUDIOS) || '9600'; }
    };
})();
