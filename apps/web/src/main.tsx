import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import IdentityGate from './identity';
import './styles.css';
createRoot(document.getElementById('root')!).render(<StrictMode><IdentityGate/></StrictMode>);
