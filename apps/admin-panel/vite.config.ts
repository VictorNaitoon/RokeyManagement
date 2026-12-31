/// <reference types="vitest/config" />
import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react-swc'
import tailwindcss from '@tailwindcss/vite'
import path from 'path'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: {
      '@': path.resolve(__dirname, './src'),
    },
  },
  test: {
    globals: true,
    environment: 'jsdom',
    include: [
      'src/tests/useInformes.test.ts',
      'src/tests/imageUploadCamera.test.tsx',
      'src/tests/CompraDetalleDialog.test.tsx',
      'src/tests/negocioLogoUpload.test.tsx',
      'src/tests/negocioBannerUpload.test.tsx',
      'src/tests/dashboardHeaderLogo.test.tsx',
      'src/tests/dashboardBanner.test.tsx',
      'src/tests/dashboardBannerAccess.test.tsx',
      'src/tests/negocioBannerAccess.test.tsx',
      'src/tests/dashboardBannerFocus.test.tsx',
      'src/tests/verifierBannerFocusProbes.test.tsx',
      'src/tests/cierreCajaDetalle.test.tsx',
      'src/tests/ventaFiadoSchema.test.ts',
      'src/tests/posFiado.test.tsx',
      'src/tests/posServiciosSelects.test.tsx',
      'src/tests/posStockMensajes.test.tsx',
      'src/tests/useRegistrarPagoVenta.test.tsx',
      'src/tests/clienteCtaCteFiado.test.tsx',
    ],
  },
  server: {
    host: '0.0.0.0',
    port: 5173,
    proxy: {
      '/api': {
        target: 'http://localhost:5147',
        changeOrigin: true,
        secure: false,
        cookieDomainRewrite: 'localhost',
        cookiePathRewrite: '/',
      },
    },
  },
})
