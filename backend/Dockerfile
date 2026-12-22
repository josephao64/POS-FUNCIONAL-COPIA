# Imagen única: build del frontend (React) + API (Express + PostgreSQL).
# Construir desde la raíz del repo:  docker build -f backend/Dockerfile -t taqueria-api:latest .

FROM node:20-alpine AS frontend
WORKDIR /src/frontend
ARG REACT_APP_VERSION=local
ENV REACT_APP_VERSION=${REACT_APP_VERSION}
COPY frontend/package*.json ./
RUN npm ci --no-audit --no-fund
COPY frontend/ ./
# Mismo origen: el frontend llama a /api en el propio dominio
ENV REACT_APP_API_URL=/api
RUN npm run build

FROM node:20-alpine
WORKDIR /app
ENV NODE_ENV=production
COPY backend/package*.json ./
RUN npm ci --omit=dev
COPY backend/ ./
COPY --from=frontend /src/frontend/build ./public
EXPOSE 8080
# Aplica migraciones incrementales pendientes (sin borrar datos) y arranca la API.
CMD ["sh", "-c", "node scripts/migrate.js && node index.js"]
